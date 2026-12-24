using System.Net.Sockets;
using System.Security.Cryptography;
using Serilog;

namespace Transfer.Core.Remote;
public sealed class RemoteFileClient(string host, int port)
{
    public string Host => host;
    public int Port => port;
    public int ServerProtocolVersion { get; private set; }
    public string? ProtocolWarning { get; private set; }
    private int statisticsRangeSupport;
    public async Task<RemoteNgDay[]> GetNgOverviewAsync(string path, DateTime start, DateTime end, CancellationToken ct = default)
    {
        var response = await CallAsync(new("ng-overview", path, StartDate: start.Date, EndDate: end.Date), ct);
        return response.NgDays ?? [];
    }

    public async Task<RemoteResponse> CallAsync(RemoteRequest request, CancellationToken ct = default)
    {
        request = request with { Protocol = RemoteProtocol.Version };
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("Command", request.Command)
            .ForContext("RemotePath", request.Path).ForContext("Host", host).ForContext("Port", port);
        // 只对只读命令重试一次，避免写操作被重复执行。
        int attempts = request.Command is "list" or "text" or "status" ? 2 : 1;
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeoutFor(request.Command));
                    using var socket = await Wire.ConnectAsync(host, port, timeout.Token);
                    var stream = socket.GetStream();
                    log.Information("开始远程文件操作；第 {Attempt} 次尝试", attempt);
                    await Wire.WriteAsync(stream, request, timeout.Token);
                    var response = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token);
                    Ensure(response);
                    ServerProtocolVersion = response.Protocol;
                    if (response.Protocol > 0 && response.Protocol != RemoteProtocol.Version)
                        ProtocolWarning = $"客户端协议 v{RemoteProtocol.Version}，服务端协议 v{response.Protocol}，请更新两端";
                    log.Information("远程文件操作成功");
                    return response;
                }
                catch (Exception ex) when (attempt < attempts && Retryable(ex, ct))
                {
                    log.Warning(ex, "远程文件操作失败，准备重试；第 {Attempt} 次", attempt);
                    await Task.Delay(500, ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            log.Debug("远程文件操作已取消");
            throw;
        }
        catch (Exception ex)
        {
            log.Error(ex, "远程文件操作失败");
            if (ex is SocketException)
                throw new IOException($"无法连接服务端 {host}:{port}，请确认服务已启动并且网络可达", ex);
            throw;
        }
    }
    private static TimeSpan TimeoutFor(string command) => command switch
    {
        "text" or "save" => TimeSpan.FromMinutes(2),
        "list" => TimeSpan.FromSeconds(20),
        "status" or "start" or "stop" => TimeSpan.FromSeconds(15),
        _ => TimeSpan.FromSeconds(30)
    };
    private static bool Retryable(Exception ex, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        return ex is IOException or SocketException or TimeoutException or OperationCanceledException;
    }
    public async Task<byte[]> ReadImageAsync(string path, CancellationToken ct = default)
    {
        var request = new RemoteRequest("image", path, Protocol: RemoteProtocol.Version);
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("RemotePath", path);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    using var socket = await Wire.ConnectAsync(host, port, timeout.Token);
                    var stream = socket.GetStream();
                    await Wire.WriteAsync(stream, request, timeout.Token);
                    var response = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token); Ensure(response);
                    if (response.Length < 0 || response.Length > RemoteFileStore.ImageLimit) throw new IOException("图片长度超过限制");
                    var bytes = new byte[(int)response.Length];
                    await stream.ReadExactlyAsync(bytes, timeout.Token);
                    log.Information("图片获取成功；长度 {Length}", bytes.Length);
                    return bytes;
                }
                catch (Exception ex) when (attempt == 1 && Retryable(ex, ct))
                {
                    log.Warning(ex, "图片获取失败，准备重试");
                    await Task.Delay(500, ct);
                }
            }
        }
        catch (Exception ex) { log.Error(ex, "图片读取失败"); throw; }
    }
    public async Task DownloadFileAsync(string path, string destination, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var request = new RemoteRequest("file", path, Protocol: RemoteProtocol.Version);
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("RemotePath", path).ForContext("LocalPath", destination);
        destination = Path.GetFullPath(destination);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromHours(24));
            using var socket = await Wire.ConnectAsync(host, port, timeout.Token);
            var stream = socket.GetStream();
            await Wire.WriteAsync(stream, request, timeout.Token);
            var header = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token); Ensure(header);
            if (header.Length < 0) throw new IOException("服务端返回的文件长度无效");
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            {
                var buffer = new byte[131072]; long received = 0;
                var timer = System.Diagnostics.Stopwatch.StartNew();
                progress?.Report(0);
                while (received < header.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, header.Length - received)), timeout.Token);
                    if (read == 0) throw new EndOfStreamException("文件下载连接中断");
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token); received += read;
                    if (timer.ElapsedMilliseconds >= 100)
                    {
                        timer.Restart();
                        progress?.Report(header.Length == 0 ? 100 : 100d * received / header.Length);
                    }
                }
                await output.FlushAsync(timeout.Token); output.Flush(true);
            }
            File.Move(temp, destination);
            progress?.Report(100);
            log.Information("文件下载完成；长度 {Length}", header.Length);
        }
        catch (Exception ex) { log.Error(ex, "文件下载失败"); throw; }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public async Task<RemoteUpdateInfo> CheckUpdateAsync(CancellationToken ct = default)
    {
        var response = await CallAsync(new("update-info"), ct);
        if (string.IsNullOrWhiteSpace(response.Version) || string.IsNullOrWhiteSpace(response.Stage)
            || response.Sha256 is not { Length: 64 } || response.Length <= 0)
            throw new IOException("服务端更新信息不完整");
        if (response.Stage != Path.GetFileName(response.Stage) || response.Stage.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("服务端返回的更新包文件名无效");
        return new RemoteUpdateInfo(response.Version, response.Stage, response.Sha256, response.Length, response.Text ?? "");
    }
    public Task DownloadUpdateAsync(RemoteUpdateInfo info, string destination, IProgress<double>? progress = null, CancellationToken ct = default)
        => DownloadPackageAsync("update-download", info, destination, progress, ct);

    public Task DownloadClassicAsync(string destination, IProgress<double>? progress = null, CancellationToken ct = default)
        => DownloadPackageAsync(ClassicClientRelease.Command, ClassicClientRelease.Info, destination, progress, ct);

    private async Task DownloadPackageAsync(string command, RemoteUpdateInfo info, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        var request = new RemoteRequest(command, Protocol: RemoteProtocol.Version);
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("UpdateVersion", info.Version);
        destination = Path.GetFullPath(destination);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromHours(24));
            using var socket = await Wire.ConnectAsync(host, port, timeout.Token);
            var stream = socket.GetStream();
            await Wire.WriteAsync(stream, request, timeout.Token);
            var header = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token); Ensure(header);
            if (header.Length != info.Length || !string.Equals(header.Sha256, info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("服务端更新包信息与清单不一致");
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                long received = 0;
                var buffer = new byte[131072];
                var timer = System.Diagnostics.Stopwatch.StartNew();
                progress?.Report(0);
                while (received < header.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, header.Length - received)), timeout.Token);
                    if (read == 0) throw new EndOfStreamException("更新包下载连接中断");
                    await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    hash.AppendData(buffer, 0, read); received += read;
                    if (timer.ElapsedMilliseconds >= 150)
                    {
                        timer.Restart();
                        progress?.Report(header.Length == 0 ? 100 : 100d * received / header.Length);
                    }
                }
                await output.FlushAsync(timeout.Token); output.Flush(true);
                string actual = Convert.ToHexString(hash.GetHashAndReset());
                if (!actual.Equals(info.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("更新包 SHA-256 校验失败");
            }
            File.Move(temp, destination);
            progress?.Report(100);
            log.Information("更新包下载并校验完成；版本 {Version}，长度 {Length}", info.Version, info.Length);
        }
        catch (Exception ex) { log.Error(ex, "更新包下载失败"); throw; }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public async Task UploadAsync(string local, string destination, bool overwrite, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        await using var input = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 131072, true);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(input, token)); input.Position = 0;
        var request = new RemoteRequest("upload", destination, Length: input.Length, Sha256: hash, Overwrite: overwrite, Protocol: RemoteProtocol.Version);
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("RemotePath", destination).ForContext("LocalPath", local);
        try
        {
            log.Information("上传开始；长度 {Length}，覆盖 {Overwrite}", input.Length, overwrite);
            using var socket = await Wire.ConnectAsync(host, port, token);
            var stream = socket.GetStream();
            await Wire.WriteAsync(stream, request, token);
            Ensure(await Wire.ReadAsync<RemoteResponse>(stream, token));
            var buffer = new byte[131072]; long sent = 0; int n;
            while ((n = await input.ReadAsync(buffer, token)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, n), token); sent += n;
                progress?.Report(input.Length == 0 ? 100 : 100d * sent / input.Length);
            }
            var final = await Wire.ReadAsync<RemoteResponse>(stream, token); Ensure(final);
            if (final.Version != hash) throw new IOException("服务端返回的上传校验值不一致");
            progress?.Report(100); log.Information("上传完成且服务端校验一致");
        }
        catch (Exception ex) { log.Error(ex, "上传失败"); throw; }
    }
    public async Task<string> CompressAsync(string path, IProgress<RemoteTransferProgress>? progress = null, CancellationToken ct = default)
    {
        var request = new RemoteRequest("compress", path, Protocol: RemoteProtocol.Version);
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("RemotePath", path);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromHours(24));
            using var socket = await Wire.ConnectAsync(host, port, timeout.Token);
            var stream = socket.GetStream();
            log.Information("请求服务端压缩文件或文件夹");
            await Wire.WriteAsync(stream, request, timeout.Token);
            while (true)
            {
                var response = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token); Ensure(response);
                log.Debug("服务端压缩进度；阶段 {Stage}，进度 {Percent:F1}，字节 {Completed}/{Total}", response.Stage, response.Percent, response.CompletedBytes, response.TotalBytes);
                progress?.Report(new(request.RequestId, path, response.Stage ?? "压缩", response.Percent, response.CompletedBytes, response.TotalBytes));
                if (response.Stage == "完成")
                {
                    string result = response.ArchivePath ?? throw new IOException("服务端未返回 ZIP 路径");
                    log.Information("服务端压缩完成；ZIP {ArchivePath}", result); return result;
                }
            }
        }
        catch (Exception ex) { log.Error(ex, "服务端压缩失败或中断"); throw; }
    }
    public Task<RemoteResponse> DeleteFileAsync(RemoteEntry entry, CancellationToken ct = default)
    {
        if (entry.IsDirectory) throw new IOException("仅支持删除文件");
        return CallAsync(new("delete", entry.Path, Version: entry.ModifiedUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), Length: entry.Length), ct);
    }
    public async Task DownloadZipAsync(string path, string destination, IProgress<RemoteTransferProgress>? progress = null, CancellationToken ct = default)
    {
        var request = new RemoteRequest("download", path, Protocol: RemoteProtocol.Version);
        destination = Path.GetFullPath(destination);
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        var log = Log.ForContext("RequestId", request.RequestId).ForContext("RemotePath", path).ForContext("LocalPath", destination);
        try
        {
            if (File.Exists(destination) || Directory.Exists(destination)) throw new IOException("本地目标已存在，请更换保存名称");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromHours(24));
            var token = timeout.Token;
            using var socket = await Wire.ConnectAsync(host, port, token);
            var stream = socket.GetStream();
            log.Information("开始下载 ZIP；临时文件 {TemporaryPath}", temp);
            await Wire.WriteAsync(stream, request, token);
            RemoteResponse header;
            do
            {
                header = await Wire.ReadAsync<RemoteResponse>(stream, token); Ensure(header);
                log.Debug("ZIP 下载准备；阶段 {Stage}，进度 {Percent:F1}", header.Stage, header.Percent);
                progress?.Report(new(request.RequestId, path, header.Stage ?? "准备下载", header.Percent, header.CompletedBytes, header.TotalBytes));
            } while (header.Stage != "接收数据");
            if (header.Length < 0 || header.Version is not { Length: 64 }) throw new IOException("服务端返回的 ZIP 长度或校验值无效");
            string actual;
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                long received = 0; byte[] buffer = new byte[131072];
                var timer = System.Diagnostics.Stopwatch.StartNew();
                progress?.Report(new(request.RequestId, path, "下载", 0, 0, header.Length));
                while (received < header.Length)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, header.Length - received)), token);
                    if (n == 0) throw new EndOfStreamException("ZIP 下载连接中断");
                    await output.WriteAsync(buffer.AsMemory(0, n), token); hash.AppendData(buffer, 0, n); received += n;
                    if (timer.ElapsedMilliseconds >= 100)
                    {
                        timer.Restart(); double percent = header.Length == 0 ? 99 : 99d * received / header.Length;
                        progress?.Report(new(request.RequestId, path, "下载", percent, received, header.Length));
                        log.Debug("ZIP 下载进度；已接收 {Received}/{Length}", received, header.Length);
                    }
                }
                await output.FlushAsync(token); output.Flush(true);
                actual = Convert.ToHexString(hash.GetHashAndReset());
            }
            if (!actual.Equals(header.Version, StringComparison.OrdinalIgnoreCase)) throw new IOException("ZIP SHA-256 校验失败，未提交本地文件");
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination);
            // 本地文件已提交，回执失败单独记录，避免用户误以为已经落盘的文件需要重下。
            try { await Wire.WriteAsync(stream, new RemoteResponse(true, Version: actual), token); }
            catch (Exception ex) { log.Warning(ex, "ZIP 已保存成功，但服务端未收到回执"); }
            progress?.Report(new(request.RequestId, path, "下载完成", 100, header.Length, header.Length));
            log.Information("ZIP 下载、校验和落盘完成；长度 {Length}，SHA256 {Sha256}", header.Length, actual);
        }
        catch (Exception ex) { log.Error(ex, "ZIP 下载失败或中断"); throw; }
        finally { if (File.Exists(temp)) { File.Delete(temp); log.Debug("清理 ZIP 下载临时文件；路径 {TemporaryPath}", temp); } }
    }
    public async Task<RemoteDictionary> GetAnnotationDictionaryAsync(CancellationToken ct = default)
        => (await CallAsync(new("annotation-dictionary"), ct)).Dictionary ?? throw new IOException("服务端未返回标注字典");
    public async Task<RemoteDictionary> AddAnnotationDictionaryItemAsync(AnnotationDictionaryKind kind, string name, CancellationToken ct = default)
        => (await CallAsync(new("annotation-dictionary-add", kind.ToString().ToLowerInvariant(), Text: name), ct)).Dictionary
            ?? throw new IOException("服务端未返回标注字典");
    public async Task<RemoteAnnotation?> GetAnnotationAsync(string path, CancellationToken ct = default)
        => (await CallAsync(new("annotation-get", path), ct)).Annotation;
    public async Task<RemoteAnnotation[]> GetAnnotationHistoryAsync(string path, CancellationToken ct = default)
        => (await GetAnnotationHistoryStateAsync(path, ct)).History;

    public async Task<(RemoteAnnotation[] History, bool? BatchHasAnnotations)> GetAnnotationHistoryStateAsync(
        string path, CancellationToken ct = default)
    {
        var response = await CallAsync(new("annotation-get", path), ct);
        return (response.Annotations ?? (response.Annotation is { } record ? [record] : []), response.BatchHasAnnotations);
    }
    public async Task<RemoteAnnotation[]> ListAnnotationsAsync(string directory, CancellationToken ct = default)
        => (await CallAsync(new("annotation-list", directory), ct)).Annotations ?? [];

    public async Task<RemoteAnnotationStatistics[]> GetAnnotationStatisticsAsync(DateTime date, CancellationToken ct = default)
    {
        try
        {
            var response = await CallAsync(new("annotation-statistics", StartDate: date.Date), ct);
            return response.AnnotationStatistics ?? throw new IOException("服务端未返回 NG 统计。");
        }
        catch (IOException ex) when (ex.Message == "未知的文件管理命令")
        {
            throw new IOException("请更新服务端以查看 NG 统计。", ex);
        }
    }
    public async Task<RemoteAnnotationStatistics[]> GetAnnotationStatisticsAsync(DateTime start, DateTime end, CancellationToken ct = default)
    {
        start = start.Date; end = end.Date;
        if (end < start || (end - start).Days >= 31 || end == DateTime.MaxValue.Date)
            throw new IOException("请选择有效的统计日期，范围最多 31 天。");
        if (Volatile.Read(ref statisticsRangeSupport) >= 0)
        {
            try
            {
                var response = await CallAsync(new("annotation-statistics-range", StartDate: start, EndDate: end), ct).ConfigureAwait(false);
                var rows = response.AnnotationStatistics ?? throw new IOException("服务端未返回 NG 统计。");
                Volatile.Write(ref statisticsRangeSupport, 1);
                return rows;
            }
            catch (IOException ex) when (ex.Message == "未知的文件管理命令") { Volatile.Write(ref statisticsRangeSupport, -1); }
        }
        return await AnnotationStatistics.ReadDaysAsync(start, end.AddDays(1), GetAnnotationStatisticsAsync, ct).ConfigureAwait(false);
    }

    // 旧版统计只有机型总数。按日期批量关联两份仓储结果，不枚举远程目录或读取图片。
    public async Task<string[]> GetPendingMachinesAsync(DateTime start, DateTime end, CancellationToken ct)
    {
        var ng = QueryNgImageExportAsync(new(start, end), null, ct);
        var annotations = GetAnnotationReportAsync(start, end, "", ct: ct);
        await Task.WhenAll(ng, annotations).ConfigureAwait(false);

        static (string Machine, DateTime Day, string Batch) Key(string machine, DateTime day, string? batch) =>
            (machine.Trim().ToUpperInvariant(), day.Date, BatchNames.Normalize(batch).ToUpperInvariant());

        var marked = new HashSet<(string Machine, DateTime Day, string Batch)>();
        foreach (var row in await annotations.ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (row.EquipmentNo is { } machine && row.AutoLineDate is { } day)
                marked.Add(Key(machine, day, row.BatchNumber));
        }
        var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await ng.ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            var key = Key(row.EquipmentNo, row.Date, row.Batch);
            if (!marked.Contains(key)) pending.Add(key.Machine);
        }
        return pending.ToArray();
    }

    public async Task<RemoteAnnotation[]> GetAnnotationReportAsync(DateTime start, DateTime end, string equipmentFilter,
        IProgress<int>? progress = null, CancellationToken ct = default, RemoteAnnotationReportFilter? filter = null)
    {
        var request = new RemoteRequest("annotation-report", Text: equipmentFilter, StartDate: start, EndDate: end,
            Protocol: RemoteProtocol.Version) { ReportFilter = filter?.Normalize() };
        return await ReadRowsAsync(request, response => response.Annotations, "标注报表",
            "当前服务端不支持直接查询标注报表，请更新服务端。", progress, ct).ConfigureAwait(false);
    }

    public Task<NgImageExportRow[]> QueryNgImageExportAsync(NgImageExportFilter filter, IProgress<int>? progress,
        CancellationToken ct) =>
        ReadRowsAsync(new RemoteRequest("ng-image-export-query", Protocol: RemoteProtocol.Version)
            { NgExportFilter = filter.Normalize() }, response => response.NgExportRows, "NG 图片查询",
            "当前服务端不支持 NG 图片查询，请更新服务端。", progress, ct);

    public async Task<NgImageExportManifest> GetNgImageExportFilesAsync(NgImageExportBatch batch, CancellationToken ct) =>
        (await CallAsync(new RemoteRequest("ng-image-export-files") { NgExportBatch = batch }, ct).ConfigureAwait(false))
            .NgExportManifest ?? throw new IOException("服务端未返回 NG 图片清单");

    private async Task<T[]> ReadRowsAsync<T>(RemoteRequest request, Func<RemoteResponse, T[]?> select,
        string label, string unsupportedMessage, IProgress<int>? progress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var idleTimeout = TimeSpan.FromMinutes(2);
        try
        {
            timeout.CancelAfter(idleTimeout);
            using var socket = await Wire.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
            var stream = socket.GetStream();
            await Wire.WriteAsync(stream, request, timeout.Token).ConfigureAwait(false);
            var rows = new List<T>();
            while (true)
            {
                timeout.CancelAfter(idleTimeout);
                var response = await Wire.ReadAsync<RemoteResponse>(stream, timeout.Token).ConfigureAwait(false);
                if (!response.Ok && response.Error == "未知的文件管理命令")
                    throw new IOException(unsupportedMessage);
                Ensure(response);
                if (response.Stage == "完成")
                {
                    if (response.Total != rows.Count) throw new IOException($"服务端返回的{label}条数不完整。");
                    return rows.ToArray();
                }
                if (select(response) is not { Length: > 0 } batch) throw new IOException($"服务端返回了无效的{label}数据。");
                rows.AddRange(batch);
                progress?.Report(rows.Count);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException($"等待服务端{label}响应超时。");
        }
    }

    public async Task<RemoteAnnotationTarget?> GetAnnotationTargetAsync(string folderPath, CancellationToken ct = default)
    {
        try { return (await CallAsync(new("annotation-target", folderPath), ct)).AnnotationTarget; }
        catch (IOException ex) when (ex.Message == "未知的文件管理命令") { return null; }
    }
    public async Task<AnnotationDatabaseInfo?> GetAnnotationDatabaseInfoAsync(bool verify, CancellationToken ct = default)
    {
        try
        {
            return (await CallAsync(new("annotation-db-info", Text: verify ? "verify" : null), ct)).AnnotationDatabase;
        }
        catch (IOException ex) when (ex.Message == "未知的文件管理命令") { return null; }
    }
    public async Task<RemoteAnnotation> SaveAnnotationAsync(string path, string categoryCode, string planCode,
        string? note, string operatorName, string? imageName = null, CancellationToken ct = default, string? ngResultId = null,
        string? categoryDictionaryId = null)
        => (await CallAsync(new("annotation-add", path, CategoryCode: categoryCode, PlanCode: planCode,
            Note: note, Operator: operatorName, ImageName: imageName)
            { NgResultId = ngResultId, RequireNgResult = ngResultId is not null, CategoryDictionaryId = categoryDictionaryId }, ct))
            .Annotation ?? throw new IOException("服务端未返回标注结果");
    public async Task<int> DeleteImageAnnotationsAsync(string folderPath, string imageName, CancellationToken ct = default, string? ngResultId = null)
        => (await CallAsync(new("annotation-delete", folderPath, ImageName: imageName)
            { NgResultId = ngResultId, RequireNgResult = ngResultId is not null }, ct)).Total;
    public async Task<RemoteAnnotation> UpdateAnnotationAsync(string folder, string image, RemoteAnnotation original,
        RemoteAnnotation changes, CancellationToken ct = default, string? ngResultId = null)
    {
        try
        {
            var response = await CallAsync(new("annotation-update", folder, CategoryCode: changes.CategoryName,
                PlanCode: changes.PlanName, Note: changes.Note, ImageName: image)
            {
                AnnotationId = original.AnnotationId, AnnotationTime = original.UpdatedAt, PreviousNote = original.Note,
                PreviousCategory = original.CategoryName, PreviousPlan = original.PlanName,
                NgResultId = ngResultId, RequireNgResult = ngResultId is not null, CategoryDictionaryId = changes.CategoryDictionaryId
            }, ct);
            return response.Annotation ?? throw new IOException("服务端未返回修改后的标注。");
        }
        catch (IOException ex) when (ex.Message == "未知的文件管理命令")
        {
            throw new IOException("当前服务端不支持修改标注，请更新服务端。", ex);
        }
    }
    private static void Ensure(RemoteResponse response) { if (!response.Ok) throw new IOException(response.Error ?? "远程操作失败"); }
}
