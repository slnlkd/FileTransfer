using Serilog.Context;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Serilog;

namespace Transfer.Core.Remote;
public sealed class RemoteFileService : IAsyncDisposable
{
    private readonly object lifecycle = new();
    private readonly ConcurrentDictionary<int, Task> connections = new();
    private readonly SemaphoreSlim uploadSlots = new(3, 3);
    private CancellationTokenSource? cancellation;
    private TcpListener? listener;
    private Task? accept;
    private Task? stopping;
    private int sequence;
    private bool disposed;
    public RemoteFileStore Store { get; }
    // 客户端静默更新包目录，默认放在服务端程序目录下的 updates。
    public string UpdateDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "updates");
    // 可选的目录过滤扩展；未设置时列表请求保持原样。
    public Func<string, string, RemoteEntry[], Task<RemoteFilterResult>>? ListFilter { get; set; }
    public Func<string, DateTime, DateTime, CancellationToken, Task<RemoteBatchKey[]>>? NgBatchQuery { get; set; }
    public Func<NgImageExportFilter, CancellationToken, IAsyncEnumerable<NgImageExportRow>>? NgImageExportQuery { get; set; }
    public AnnotationDatabaseDiagnostics? AnnotationDiagnostics { get; set; }
    public event Action<string>? Activity;
    public event Action<RemoteTransferProgress>? TransferProgress;
    public int Port => (listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;
    public RemoteFileService(string root, IAnnotationRepository? annotations = null)
    {
        Store = new(root);
        AnnotationRepository = annotations;
    }
    // 标注仓储；启动时可替换成 Oracle 实现，未设置时回退到本地 JSON 文件。
    public IAnnotationRepository? AnnotationRepository { get; set; }
    private AnnotationStore? annotationStore;
    private AnnotationStore Annotations
    {
        get
        {
            if (annotationStore is not null) return annotationStore;
            lock (lifecycle)
            {
                AnnotationRepository ??= new JsonAnnotationRepository(AppLogging.GetSettingsPath("annotations.json"));
                return annotationStore ??= new AnnotationStore(Store, AnnotationRepository);
            }
        }
    }
    public void Start(int port)
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (listener != null || stopping is { IsCompleted: false }) throw new IOException("服务正在运行或停止");
            var next = new TcpListener(IPAddress.Any, port);
            try { next.Start(); } catch { next.Stop(); throw; }
            var source = new CancellationTokenSource();
            listener = next; cancellation = source;
            accept = Task.Run(() => AcceptAsync(next, source.Token));
            Log.Information("远程文件管理 TCP 服务启动；根目录 {Root}，端口 {Port}", Store.Root, Port);
        }
    }
    private async Task AcceptAsync(TcpListener current, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await current.AcceptTcpClientAsync(ct);
                int id = Interlocked.Increment(ref sequence);
                connections[id] = HandleAsync(client, id, ct);
                _ = connections[id].ContinueWith(t => { connections.TryRemove(id, out _); }, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (SocketException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Log.Error(ex, "远程文件管理监听异常"); throw; }
    }
    private async Task HandleAsync(TcpClient client, int id, CancellationToken stop)
    {
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            var ct = timeout.Token;
            var stream = client.GetStream();
            var log = Log.ForContext("ConnectionId", id).ForContext("RemoteEndpoint", client.Client.RemoteEndPoint?.ToString());
            bool sendingBinary = false;
            RemoteRequest? active = null;
            try
            {
                var request = await Wire.ReadAsync<RemoteRequest>(stream, ct);
                active = request;
                if (request.Command is "compress" or "download" or "file" or "update-download" or ClassicClientRelease.Command) timeout.CancelAfter(TimeSpan.FromHours(24));
                using var requestContext = LogContext.PushProperty("RequestId", request.RequestId);
                using var pathContext = LogContext.PushProperty("RemotePath", request.Path);
                log = log.ForContext("RequestId", request.RequestId).ForContext("Command", request.Command).ForContext("RemotePath", request.Path);
                log.Information("远程文件请求开始；长度 {Length}，覆盖 {Overwrite}", request.Length, request.Overwrite);
                RemoteResponse response;
                switch (request.Command)
                {
                    case "hello": response = new(true, Protocol: RemoteProtocol.Version); break;
                    case "annotation-db-info":
                        response = new(true)
                        {
                            AnnotationDatabase = AnnotationDiagnostics is { } diagnostics
                                ? await diagnostics.ReadAsync(request.Text == "verify", stop, ct) : null
                        };
                        break;
                    case "update-info":
                        var update = ReadUpdateManifest();
                        string updatePath = Path.Combine(UpdateDirectory, update.File);
                        var updateFile = new FileInfo(updatePath);
                        if (!updateFile.Exists) throw new IOException("更新包不存在：" + update.File);
                        response = new(true, Version: update.Version, Text: update.Notes ?? "", Sha256: update.Sha256,
                            Length: updateFile.Length, Stage: update.File);
                        break;
                    case ClassicClientRelease.Command:
                    case "update-download":
                        bool classic = request.Command == ClassicClientRelease.Command;
                        var download = classic
                            ? new UpdateManifest(ClassicClientRelease.Version, ClassicClientRelease.FileName, ClassicClientRelease.Sha256, null)
                            : ReadUpdateManifest();
                        string downloadPath = Path.Combine(UpdateDirectory, download.File);
                        if (!File.Exists(downloadPath)) throw new IOException("更新包不存在：" + download.File);
                        await using (var updateStream = new FileStream(downloadPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true))
                        {
                            if (classic && !await ClassicClientRelease.VerifyAsync(updateStream, ct))
                                throw new IOException("服务端经典版安装包与原始 2.3.0 不一致，请联系管理员。");
                            await Wire.WriteAsync(stream, new RemoteResponse(true, Length: updateStream.Length, Sha256: download.Sha256), ct);
                            sendingBinary = true;
                            await updateStream.CopyToAsync(stream, ct);
                        }
                        Activity?.Invoke(request.Command + "  " + download.File);
                        log.Information("更新包发送完成；版本 {Version}，文件 {UpdateFile}", download.Version, download.File);
                        return;
                    case "list": response = await ListAsync(request, ct); break;
                    case "text": response = await Store.ReadTextAsync(request.Path, ct); break;
                    case "file":
                        string filePath = Store.Resolve(request.Path);
                        if (Directory.Exists(filePath)) throw new IOException("文件夹请通过压缩下载");
                        await using (var fileInput = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 131072, true))
                        {
                            await Wire.WriteAsync(stream, new RemoteResponse(true, Length: fileInput.Length), ct);
                            sendingBinary = true;
                            await fileInput.CopyToAsync(stream, ct);
                        }
                        log.Information("文件发送完成；路径 {RemotePath}", request.Path);
                        Activity?.Invoke("file  " + request.Path);
                        return;
                    case "image":
                        string imagePath = Store.Resolve(request.Path);
                        if (Path.GetExtension(imagePath).ToLowerInvariant() is not (".jpg" or ".png")) throw new IOException("仅支持 jpg、png 图片查看");
                        await using (var input = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true))
                        {
                            if (input.Length > RemoteFileStore.ImageLimit) throw new IOException("图片预览不能超过 64 MiB");
                            await Wire.WriteAsync(stream, new RemoteResponse(true, Length: input.Length), ct);
                            sendingBinary = true;
                            await input.CopyToAsync(stream, ct);
                        }
                        log.Information("图片发送完成");
                        Activity?.Invoke("image  " + request.Path);
                        return;
                    case "status": response = new(true, Process: Store.Status(request.Path)); break;
                    case "annotation-dictionary": response = new(true, Dictionary: await Annotations.DictionaryAsync(ct)); break;
                    case "annotation-dictionary-add": response = new(true, Dictionary: await Annotations.AddDictionaryItemAsync(request.Path, request.Text, ct)); break;
                    case "annotation-list": response = new(true, Annotations: await Annotations.ListAsync(request.Path, ct)); break;
                    case "annotation-statistics":
                        response = new(true) { AnnotationStatistics = await Annotations.ReadStatisticsAsync(request.StartDate, ct) };
                        break;
                    case "annotation-statistics-range":
                        response = new(true) { AnnotationStatistics = await Annotations.ReadStatisticsAsync(request.StartDate, request.EndDate, ct) };
                        break;
                    case "annotation-report":
                        if (await SendRowsAsync(stream,
                            token => Annotations.ReadReportAsync(request.StartDate, request.EndDate, request.Text, token, request.ReportFilter),
                            rows => new(true, Annotations: rows), ct) is not { } report) return;
                        response = report;
                        break;
                    case "ng-image-export-query":
                        var exportQuery = NgImageExportQuery ?? throw new IOException("服务端未配置 NG 图片导出查询");
                        var exportFilter = request.NgExportFilter?.Normalize() ?? throw new IOException("缺少 NG 图片查询条件");
                        if (await SendRowsAsync(stream, token => exportQuery(exportFilter, token),
                            rows => new(true) { NgExportRows = rows }, ct) is not { } exportRows) return;
                        response = exportRows;
                        break;
                    case "ng-image-export-files":
                        var exportBatch = request.NgExportBatch ?? throw new IOException("缺少 NG 图片批次");
                        response = new(true) { NgExportManifest = NgImageExportFiles.Read(Store, exportBatch, ct) };
                        break;
                    case "ng-overview":
                        var query = NgBatchQuery ?? throw new IOException("服务端未配置 NG 总览查询");
                        response = new(true, NgDays: await Annotations.GetNgOverviewAsync(request.Path, request.StartDate, request.EndDate, query, ct));
                        break;
                    case "annotation-get":
                        var (history, batchHasAnnotations) = await Annotations.GetHistoryStateAsync(request.Path, ct);
                        response = new(true, Annotation: history.FirstOrDefault(), Annotations: history)
                            { BatchHasAnnotations = batchHasAnnotations };
                        break;
                    case "annotation-target":
                        response = new(true) { AnnotationTarget = await Annotations.GetTargetAsync(request.Path, ct) };
                        break;
                    case "annotation-add":
                    case "annotation-save": response = new(true, Annotation: await Annotations.SaveAsync(request, ct)); break;
                    case "annotation-update": response = new(true, Annotation: await Annotations.UpdateAsync(request, ct)); break;
                    case "annotation-delete":
                        response = new(true, Total: await Annotations.DeleteImageAsync(request.Path, request.ImageName, ct,
                            request.RequireNgResult, request.NgResultId));
                        break;
                    case "compress":
                        await ReportAsync(stream, request, "等待压缩", 0, 0, 0, ct);
                        await Store.Mutation.WaitAsync(ct);
                        try
                        {
                            string archive = await RemoteArchives.CreateAsync(Store, request.Path,
                                (stage, percent, done, total) => ReportAsync(stream, request, stage, percent, done, total, ct), ct);
                            Store.InvalidateListings();
                            response = new(true, Stage: "完成", Percent: 100, ArchivePath: archive);
                        }
                        finally { Store.Mutation.Release(); }
                        TransferProgress?.Invoke(new(request.RequestId, request.Path, "压缩完成", 100));
                        break;
                    case "download":
                        string zip = Store.Resolve(request.Path);
                        if (!zip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new IOException("当前只提供 ZIP 下载");
                        await using (var input = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true))
                        {
                            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                            var buffer = new byte[131072]; long hashed = 0; int read;
                            var timer = System.Diagnostics.Stopwatch.StartNew();
                            await ReportAsync(stream, request, "计算校验值", 0, 0, input.Length, ct);
                            while ((read = await input.ReadAsync(buffer, ct)) > 0)
                            {
                                hash.AppendData(buffer, 0, read); hashed += read;
                                if (timer.ElapsedMilliseconds >= 200)
                                { timer.Restart(); await ReportAsync(stream, request, "计算校验值", input.Length == 0 ? 100 : 100d * hashed / input.Length, hashed, input.Length, ct); }
                            }
                            string sha256 = Convert.ToHexString(hash.GetHashAndReset()); input.Position = 0;
                            log.Information("ZIP 校验值计算完成，开始发送；长度 {Length}，SHA256 {Sha256}", input.Length, sha256);
                            await Wire.WriteAsync(stream, new RemoteResponse(true, Version: sha256, Length: input.Length, Stage: "接收数据"), ct);
                            sendingBinary = true;
                            long sent = 0;
                            TransferProgress?.Invoke(new(request.RequestId, request.Path, "发送 ZIP", 0, 0, input.Length));
                            while ((read = await input.ReadAsync(buffer, ct)) > 0)
                            {
                                await stream.WriteAsync(buffer.AsMemory(0, read), ct); sent += read;
                                if (timer.ElapsedMilliseconds >= 200)
                                {
                                    timer.Restart();
                                    log.Debug("ZIP 发送进度；已发送 {Sent}/{Length}", sent, input.Length);
                                    TransferProgress?.Invoke(new(request.RequestId, request.Path, "发送 ZIP", input.Length == 0 ? 100 : 100d * sent / input.Length, sent, input.Length));
                                }
                            }
                            // 等待客户端落盘和校验回执，服务端不把“已写入网络”误报为“下载完成”。
                            var receipt = await Wire.ReadAsync<RemoteResponse>(stream, ct);
                            if (!receipt.Ok || receipt.Version != sha256) throw new IOException("客户端未确认下载成功：" + receipt.Error);
                            TransferProgress?.Invoke(new(request.RequestId, request.Path, "下载完成", 100, sent, sent));
                            log.Information("ZIP 下载完成且收到客户端校验回执；长度 {Length}，SHA256 {Sha256}", sent, sha256);
                            Activity?.Invoke("下载完成  " + request.Path);
                        }
                        return;
                    case "upload":
                        await uploadSlots.WaitAsync(ct);
                        try { response = await ReceiveUploadAsync(stream, request, ct); }
                        finally { uploadSlots.Release(); }
                        break;
                    case "save":
                    case "mkdir":
                    case "delete":
                    case "start":
                    case "stop":
                        await Store.Mutation.WaitAsync(ct);
                        try
                        {
                            response = request.Command switch
                            {
                                "save" => await Store.SaveTextAsync(request, ct),
                                "start" => new(true, Process: Store.StartProcess(request.Path)),
                                "stop" => new(true, Process: await Store.StopProcessAsync(request.Path, ct)),
                                "delete" => DeleteFile(request),
                                _ => CreateFolder(request.Path)
                            };
                            Store.InvalidateListings();
                        }
                        finally { Store.Mutation.Release(); }
                        break;
                    default: throw new IOException("未知的文件管理命令");
                }
                if (response.Protocol == 0) response = response with { Protocol = RemoteProtocol.Version };
                if (request.Protocol != RemoteProtocol.Version && response.Warning is null)
                    response = response with { Warning = $"客户端协议 v{request.Protocol} 与服务端 v{RemoteProtocol.Version} 不一致，请更新两端" };
                await Wire.WriteAsync(stream, response, ct);
                log.Information("远程文件请求完成");
                Activity?.Invoke($"{request.Command}  {request.Path}");
            }
            catch (Exception ex)
            {
                if (active?.Command is "compress" or "download") TransferProgress?.Invoke(new(active.RequestId, active.Path, "失败或中断：" + ex.Message, 0));
                if (stop.IsCancellationRequested) log.Debug(ex, "服务停止，取消远程操作");
                else { log.Error(ex, "远程文件请求失败"); Activity?.Invoke("失败：" + ex.Message); }
                if (!sendingBinary)
                    try { await Wire.WriteAsync(stream, new RemoteResponse(false, ex.Message), ct); }
                    catch (Exception reply) { log.Debug(reply, "返回文件管理错误响应失败"); }
            }
        }
    }
    private static async Task<RemoteResponse?> SendRowsAsync<T>(Stream stream, Func<CancellationToken, IAsyncEnumerable<T>> read,
        Func<T[], RemoteResponse> packet, CancellationToken ct)
    {
        const int batchSize = 128;
        using var report = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var disconnect = CancelQueryOnDisconnectAsync(stream, report);
        try
        {
            var batch = new List<T>(batchSize);
            int total = 0;
            await foreach (var row in read(report.Token))
            {
                batch.Add(row);
                total++;
                if (batch.Count < batchSize) continue;
                await Wire.WriteAsync(stream, packet(batch.ToArray()), report.Token);
                batch.Clear();
            }
            if (batch.Count > 0)
                await Wire.WriteAsync(stream, packet(batch.ToArray()), report.Token);
            return new(true, Total: total, Stage: "完成");
        }
        catch (OperationCanceledException) when (report.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            report.Cancel();
            await disconnect;
        }
    }

    private static async Task CancelQueryOnDisconnectAsync(Stream stream, CancellationTokenSource report)
    {
        // 查询请求发出后客户端只接收数据，关闭连接时及时取消数据库读取。
        try
        {
            if (await stream.ReadAsync(new byte[1], report.Token) != 0)
                Log.Debug("查询接收期间出现额外请求数据，结束当前查询");
        }
        catch (OperationCanceledException) when (report.IsCancellationRequested) { return; }
        catch (IOException) { }
        report.Cancel();
    }

    private async Task ReportAsync(Stream stream, RemoteRequest request, string stage, double percent, long completed, long total, CancellationToken ct)
    {
        TransferProgress?.Invoke(new(request.RequestId, request.Path, stage, percent, completed, total));
        Log.Debug("远程传输进度；阶段 {Stage}，进度 {Percent:F1}，字节 {Completed}/{Total}", stage, percent, completed, total);
        await Wire.WriteAsync(stream, new RemoteResponse(true, Stage: stage, Percent: percent, CompletedBytes: completed, TotalBytes: total), ct);
    }
    private sealed record UpdateManifest(string Version, string File, string Sha256, string? Notes);
    private UpdateManifest ReadUpdateManifest()
    {
        string path = Path.Combine(UpdateDirectory, "manifest.json");
        if (!File.Exists(path)) throw new IOException("服务端未配置更新清单");
        var manifest = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.File)
            || manifest.Sha256 is not { Length: 64 })
            throw new IOException("更新清单格式无效");
        if (Path.IsPathRooted(manifest.File) || manifest.File.Contains("..") || manifest.File.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("更新清单中的文件名无效");
        return manifest;
    }
    private async Task<RemoteResponse> ListAsync(RemoteRequest request, CancellationToken ct)
    {
        var entries = Store.ListForRequest(request.Path, request.Skip, request.Take, ct);
        string rootName = Path.GetFileName(Store.Root);
        string? warning = null;
        if (request.Filter is not null && ListFilter is null)
        {
            Log.Warning("客户端请求目录过滤，但服务端未启用过滤器；过滤器 {Filter}", request.Filter);
            warning = "服务端未启用目录过滤，已显示全部文件夹";
        }
        else if (request.Filter is not null && ListFilter is not null)
        {
            try
            {
                var filtered = await ListFilter(request.Filter, request.Path, entries);
                entries = filtered.Entries; warning = filtered.Warning;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "目录过滤失败，回退显示全部；过滤器 {Filter}，路径 {RemotePath}", request.Filter, request.Path);
                warning = "目录过滤失败，已显示全部：" + ex.Message;
            }
        }
        if (request.FoldersOnly) entries = entries.Where(e => e.IsDirectory).ToArray();
        int total = entries.Length;
        if (request.Take > 0) entries = entries.Skip(Math.Max(0, request.Skip)).Take(request.Take).ToArray();
        return new(true, Entries: entries, RootName: rootName, Warning: warning, Total: total);
    }
    private RemoteResponse CreateFolder(string relative)
    {
        string path = Store.Resolve(relative);
        if (Directory.Exists(path) || File.Exists(path)) throw new IOException("同名文件或文件夹已存在");
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new IOException("父文件夹不存在，请先刷新");
        Directory.CreateDirectory(path);
        return new(true);
    }
    private RemoteResponse DeleteFile(RemoteRequest request)
    {
        string path = Store.Resolve(request.Path);
        if (Directory.Exists(path)) throw new IOException("仅支持删除文件，不能删除文件夹或共享根目录");
        var file = new FileInfo(path);
        if (!file.Exists) throw new IOException("文件不存在，请刷新列表");
        if (request.Version != file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) || request.Length != file.Length)
            throw new IOException("文件在列表加载后已发生变化，请刷新后再确认删除");
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var state = Store.Status(request.Path);
            if (state.ProcessIds.Length > 0 || state.Detail != null) throw new IOException("请先停止 EXE 并确认状态后再删除");
        }
        Log.Warning("执行服务端文件删除；路径 {RemotePath}，长度 {Length}，修改时间 {ModifiedUtc}", request.Path, file.Length, file.LastWriteTimeUtc);
        File.Delete(path);
        Log.Information("服务端文件删除成功；路径 {RemotePath}", request.Path);
        return new(true);
    }
    private string ValidateUploadTarget(RemoteRequest request)
    {
        string path = Store.Resolve(request.Path);
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new IOException("上传目标文件夹不存在");
        if (Directory.Exists(path)) throw new IOException("目标路径是文件夹");
        if (File.Exists(path) && !request.Overwrite) throw new IOException("目标文件已存在，需要选择覆盖");
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            var state = Store.Status(request.Path);
            if (state.ProcessIds.Length > 0 || state.Detail != null) throw new IOException("上传前请停止对应 EXE 并确认运行状态");
        }
        return path;
    }
    private async Task<RemoteResponse> ReceiveUploadAsync(Stream stream, RemoteRequest request, CancellationToken ct)
    {
        if (request.Length < 0 || request.Sha256 is not { Length: 64 }) throw new IOException("上传长度或 SHA-256 无效");
        string path = ValidateUploadTarget(request);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, ".remote-upload-" + Guid.NewGuid().ToString("N"));
        try
        {
            string actual;
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await Wire.WriteAsync(stream, new RemoteResponse(true), ct);
                long remaining = request.Length;
                var buffer = new byte[131072];
                while (remaining > 0)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), ct);
                    if (read == 0) throw new EndOfStreamException("上传中断，原目标文件保持不变");
                    await output.WriteAsync(buffer.AsMemory(0, read), ct); hash.AppendData(buffer, 0, read); remaining -= read;
                }
                await output.FlushAsync(ct); output.Flush(true);
                actual = Convert.ToHexString(hash.GetHashAndReset());
            }
            if (!actual.Equals(request.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("上传 SHA-256 不一致，未替换目标文件");
            ct.ThrowIfCancellationRequested();
            await Store.Mutation.WaitAsync(ct);
            try
            {
                path = ValidateUploadTarget(request);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, path, request.Overwrite);
                Store.InvalidateListings();
            }
            finally { Store.Mutation.Release(); }
            Log.Information("上传提交成功；路径 {RemotePath}，长度 {Length}，校验值 {Sha256}", request.Path, request.Length, actual);
            return new(true, Version: actual);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public Task StopAsync()
    {
        lock (lifecycle)
        {
            if (stopping is { IsCompleted: false }) return stopping;
            if (listener == null) return Task.CompletedTask;
            var current = listener; var source = cancellation!; var loop = accept!;
            stopping = Task.Run(async () =>
            {
                Log.Information("停止远程文件管理服务；活动请求 {Count}", connections.Count);
                try
                {
                    source.Cancel(); current.Stop();
                    try { await loop; } finally { await Task.WhenAll(connections.Values.ToArray()); }
                }
                finally { lock (lifecycle) { listener = null; accept = null; cancellation = null; connections.Clear(); source.Dispose(); } }
            });
            return stopping;
        }
    }
    public async ValueTask DisposeAsync()
    {
        lock (lifecycle) { if (disposed) return; disposed = true; }
        try { await StopAsync(); }
        finally { uploadSlots.Dispose(); Store.Mutation.Dispose(); }
    }
}
