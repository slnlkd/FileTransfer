using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

internal sealed record NgExportProgress(string Stage, string Detail, int Completed = 0, int? Total = null);
internal sealed record NgExportIssue(string Kind, string Source, string Target, string Message);
internal sealed record NgExportResult(int Saved, int Failed, int Total, bool Cancelled, NgExportIssue[] Issues, int Skipped = 0);
internal sealed record NgExportCount(string Label, int Count);

internal sealed class NgImageExportViewModel(RemoteFileClient queryClient,
    IReadOnlyList<string> endpoints, Func<string, int, RemoteFileClient> createPeer)
{
    private sealed record BatchSelection(NgImageExportBatch Batch, string[] Recipes);
    private sealed record SourceBatches(string Host, string Name, BatchSelection[] Batches);
    private sealed record Download(string Source, RemoteFileClient Client, NgImageExportBatch Batch, NgImageExportFile File, string? Recipe);
    private static readonly string[] ModelOrder = ["616", "9100", "AR3000", "AR7000"];
    private sealed class DownloadTimeout(CancellationTokenSource source) : IProgress<double>
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
        public void Report(double _) => source.CancelAfter(Limit);
    }

    private SourceBatches[] sources = [];
    private bool groupByRecipe;
    public int BatchCount => sources.Sum(source => source.Batches.Length);
    public int? RecipeCount { get; private set; }
    public NgExportCount[] ModelCounts { get; private set; } = [];
    public NgExportCount[] SourceCounts { get; private set; } = [];

    public void ClearQuery()
    {
        sources = [];
        groupByRecipe = false;
        RecipeCount = null;
        ModelCounts = SourceCounts = [];
    }

    public async Task QueryAsync(NgImageExportFilter filter, IProgress<int> progress, CancellationToken ct, bool excludeRecipe = false)
    {
        filter = filter.Normalize();
        // Older export servers treat RecipeNo as an exact match.
        var rows = await queryClient.QueryNgImageExportAsync(filter with { RecipeNo = "" }, progress, ct);
        ct.ThrowIfCancellationRequested();
        groupByRecipe = filter.RecipeNo.Length > 0;
        var matchingRows = groupByRecipe
            ? rows.Where(row => row.RecipeNo.Contains(filter.RecipeNo, StringComparison.OrdinalIgnoreCase) != excludeRecipe)
            : rows;
        sources = matchingRows.GroupBy(row => HostKey(row.ServerName), StringComparer.OrdinalIgnoreCase)
            .Select(group => new SourceBatches(group.Key, group.Key.Length == 0 ? "未填写服务器" : group.First().ServerName.Trim(),
                group.GroupBy(row => (row.Date.Date, row.EquipmentNo.ToUpperInvariant(), row.Batch.ToUpperInvariant()))
                    .Select(batch => new BatchSelection(batch.First().BatchKey,
                        batch.Select(row => row.RecipeNo.Trim()).Where(recipe => recipe.Length > 0 || excludeRecipe).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
                    .ToArray()))
            .ToArray();
        var batches = sources.SelectMany(source => source.Batches).ToArray();
        RecipeCount = groupByRecipe
            ? batches.SelectMany(item => item.Recipes).Where(recipe => recipe.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            : null;
        var modelCounts = batches.GroupBy(item => item.Batch.EquipmentType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> displayedModels = filter.EquipmentType.Length == 0
            ? ModelOrder.Concat(modelCounts.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            : [filter.EquipmentType];
        ModelCounts = displayedModels.Select(type => new NgExportCount(type, modelCounts.GetValueOrDefault(type))).ToArray();
        SourceCounts = sources.OrderBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
            .Select(source => new NgExportCount(source.Name, source.Batches.Length)).ToArray();
    }

    public async Task<NgExportResult> ExportAsync(string directory, IProgress<NgExportProgress> progress, CancellationToken ct)
    {
        string root = Path.GetFullPath(directory);
        var downloads = new List<Download>();
        var issues = new List<NgExportIssue>();
        int saved = 0, failed = 0, processed = 0, skipped = 0;
        bool cancelled = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            CheckDestinationAccess(root);
            foreach (var group in sources)
            {
                ct.ThrowIfCancellationRequested();
                string source = group.Name;
                var batches = group.Batches;
                var client = FindSource(group.Host);
                if (client is null)
                {
                    issues.Add(new("服务器未配置", source, "", $"{batches.Length} 批找不到对应端点"));
                    continue;
                }

                bool responded = false;
                for (int i = 0; i < batches.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var selection = batches[i];
                    var batch = selection.Batch;
                    string target = Describe(batch);
                    progress.Report(new("正在查找图片", $"{source} · {target}（{i + 1}/{batches.Length} 批）"));
                    NgImageExportManifest manifest;
                    try { manifest = await client.GetNgImageExportFilesAsync(batch, ct); }
                    catch (IOException ex) when (ex.Message == "未知的文件管理命令")
                    {
                        issues.Add(new("服务端版本过旧", source, "", $"请更新该服务端，剩余 {batches.Length - i} 批未检查"));
                        break;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested
                        && (IsConnectionFailure(ex) || (!responded && ex is OperationCanceledException or TimeoutException)))
                    {
                        issues.Add(new("服务器不可用", source, "", $"连接失败或超时，剩余 {batches.Length - i} 批未检查"));
                        break;
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        issues.Add(new("查找超时", source, target, "读取该批次的图片清单超时"));
                        continue;
                    }
                    catch (IOException ex) when (!ct.IsCancellationRequested)
                    {
                        responded = true;
                        issues.Add(new("查找失败", source, target, ex.Message));
                        continue;
                    }
                    responded = true;
                    if (!manifest.DirectoryFound)
                        issues.Add(new("目录缺失", source, target, "共享目录中找不到该批次"));
                    else if (manifest.Files.Length == 0)
                        issues.Add(new("无匹配图片", source, target, "没有符合命名和倍数规则的 AI 图片"));
                    if (manifest.SkippedMagnification > 0)
                        issues.Add(new("倍数不明", source, target, $"跳过 {manifest.SkippedMagnification} 张无高低倍后缀的图片"));
                    if (groupByRecipe && selection.Recipes.Length > 0)
                    {
                        foreach (string recipe in selection.Recipes)
                            downloads.AddRange(manifest.Files.Select(file => new Download(source, client, batch, file, recipe.Length > 0 ? recipe : null)));
                    }
                    else
                        downloads.AddRange(manifest.Files.Select(file => new Download(source, client, batch, file, null)));
                }
            }

            downloads = downloads.DistinctBy(item =>
                $"{HostKey(item.Client.Host)}:{item.Client.Port}\n{item.File.Path.Replace('\\', '/')}\n{item.Recipe}",
                StringComparer.OrdinalIgnoreCase).ToList();
            var offline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var download in downloads)
            {
                ct.ThrowIfCancellationRequested();
                string detail = $"{download.Source} · {download.File.Name}";
                progress.Report(new("正在导出", detail, processed, downloads.Count));
                if (offline.Contains(download.Source))
                {
                    failed++;
                }
                else
                {
                    try
                    {
                        string directoryPath = DestinationDirectory(root, download);
                        string name = SafeName(download.File.Name);
                        string temporary = Path.Combine(directoryPath, $".ng-export-{Guid.NewGuid():N}.tmp");
                        try
                        {
                            using var transfer = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            var timeout = new DownloadTimeout(transfer);
                            timeout.Report(0);
                            await download.Client.DownloadFileAsync(download.File.Path, temporary, timeout, transfer.Token);
                            ct.ThrowIfCancellationRequested();
                            CheckDirectory(directoryPath);
                            string? destination = await FindDestinationAsync(directoryPath, name, temporary, ct);
                            ct.ThrowIfCancellationRequested();
                            if (destination is null) skipped++;
                            else
                            {
                                File.Move(temporary, destination);
                                saved++;
                            }
                        }
                        finally { if (File.Exists(temporary)) File.Delete(temporary); }
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested && IsConnectionFailure(ex))
                    {
                        offline.Add(download.Source);
                        issues.Add(new("下载中断", download.Source, download.File.Name, "服务器不可用，该服务器剩余图片无法下载"));
                        failed++;
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        issues.Add(new("下载超时", download.Source, $"{Describe(download.Batch)}/{download.File.Name}", "图片传输等待超时"));
                        failed++;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or UnauthorizedAccessException or SocketException)
                    {
                        issues.Add(new("下载失败", download.Source, $"{Describe(download.Batch)}/{download.File.Name}", ex.Message));
                        failed++;
                    }
                }
                processed++;
                progress.Report(new("正在导出", detail, processed, downloads.Count));
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested && (ex is OperationCanceledException or IOException or SocketException))
        {
            cancelled = true;
        }
        return new(saved, failed, downloads.Count, cancelled, issues.ToArray(), skipped);
    }

    private RemoteFileClient? FindSource(string server)
    {
        if (server.Length == 0) return null;
        if (HostKey(queryClient.Host).Equals(server, StringComparison.OrdinalIgnoreCase)) return queryClient;
        foreach (string endpoint in endpoints)
        {
            if (EndpointSettingsService.TryParseEndpoint(endpoint, out var host, out int port)
                && HostKey(host).Equals(server, StringComparison.OrdinalIgnoreCase))
                return createPeer(server, port);
        }
        return null;
    }

    private static string HostKey(string value)
    {
        string host = EndpointSettingsService.ResolvePresetHost(value.Trim());
        return IPAddress.TryParse(host, out var ip) ? ip.ToString() : host;
    }

    private static string Describe(NgImageExportBatch batch) => $"{batch.Date:yyyy-MM-dd} · {batch.EquipmentNo} · {batch.Batch}";

    private static bool IsConnectionFailure(Exception ex) =>
        (ex as SocketException ?? ex.InnerException as SocketException)?.SocketErrorCode
            is SocketError.ConnectionRefused or SocketError.HostUnreachable or SocketError.NetworkUnreachable
                or SocketError.HostNotFound or SocketError.NetworkDown or SocketError.AddressNotAvailable;

    private static string DestinationDirectory(string root, Download download)
    {
        var batch = download.Batch;
        if (download.File.Magnification is not ("高倍" or "低倍"))
            throw new IOException("服务端返回的图片倍数无效");
        string date = batch.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string model = SafeName(download.File.EquipmentType);
        string[] segments = download.Recipe is { } recipe
            ? [$"{date}_{model}", RecipeFolder(recipe), download.File.Magnification]
            : [$"{date}_{model}", download.File.Magnification];
        string directory = root;
        foreach (string segment in segments)
        {
            directory = Path.Combine(directory, segment);
            Directory.CreateDirectory(directory);
            CheckDirectory(directory);
        }

        return directory;
    }

    private static async Task<string?> FindDestinationAsync(string directory, string name, string temporary, CancellationToken ct)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        long length = new FileInfo(temporary).Length;
        byte[]? hash = null;
        // Scan the whole collision family: a previous numbered copy may remain after a gap.
        // Keep distinct source names and Recipe directories independent.
        foreach (string existing in Directory.EnumerateFiles(directory))
        {
            ct.ThrowIfCancellationRequested();
            string existingName = Path.GetFileName(existing);
            if (!existingName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                if (!Path.GetExtension(existingName).Equals(extension, StringComparison.OrdinalIgnoreCase)) continue;
                string existingStem = Path.GetFileNameWithoutExtension(existingName);
                if (!existingStem.StartsWith(stem + "_", StringComparison.OrdinalIgnoreCase)
                    || !int.TryParse(existingStem.AsSpan(stem.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int suffix)
                    || suffix < 2) continue;
            }
            if ((File.GetAttributes(existing) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("导出目录中的同名文件不能是链接");
            if (new FileInfo(existing).Length != length) continue;
            if (hash is null)
            {
                await using var input = File.OpenRead(temporary);
                hash = await SHA256.HashDataAsync(input, ct);
            }
            await using var candidate = File.OpenRead(existing);
            byte[] candidateHash = await SHA256.HashDataAsync(candidate, ct);
            if (hash.AsSpan().SequenceEqual(candidateHash)) return null;
        }
        string destination = Path.Combine(directory, name);
        for (int suffix = 2; File.Exists(destination) || Directory.Exists(destination); suffix++)
            destination = Path.Combine(directory, $"{stem}_{suffix}{extension}");
        return destination;
    }

    private static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.EndsWith('.') || name.EndsWith(' '))
            throw new IOException("导出路径包含无效名称");
        return name;
    }

    private static string RecipeFolder(string recipe)
    {
        var invalid = Path.GetInvalidFileNameChars();
        int end = recipe.TrimEnd('.', ' ').Length;
        string folder = string.Concat(recipe.Select((ch, index) =>
            index >= end || ch == '%' || invalid.Contains(ch) ? $"%{(int)ch:X4}" : ch.ToString()));
        string stem = folder.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³')))
            folder = $"%{(int)folder[0]:X4}" + folder[1..];
        return SafeName(folder);
    }

    private static void CheckDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("导出目录必须是实际的本地文件夹");
    }

    private static void CheckDestinationAccess(string path)
    {
        CheckDirectory(path);
        string probe = Path.Combine(path, $".ng-export-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException($"当前客户端无法在「{path}」创建或清理导出目录，请检查该目录的写入权限。", ex);
        }
    }
}
