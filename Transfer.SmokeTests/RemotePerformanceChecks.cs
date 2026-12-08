using System.Net.Sockets;
using System.Security.Cryptography;
using Transfer.Core;
using Transfer.Core.Remote;

internal static class RemotePerformanceChecks
{
    public static async Task RunAsync(string testRoot, Action<bool, string> check)
    {
        CheckDirectorySnapshots(check);
        string root = Path.Combine(testRoot, "remote-performance");
        Directory.CreateDirectory(root);
        await using var server = new RemoteFileService(root);
        server.Start(0);
        var client = new RemoteFileClient("127.0.0.1", server.Port);
        using var slow = new TcpClient();
        await slow.ConnectAsync("127.0.0.1", server.Port);
        byte[] bytes = [1, 2, 3, 4];
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await Wire.WriteAsync(slow.GetStream(), new RemoteRequest("upload", "slow.bin", Length: bytes.Length, Sha256: hash), timeout.Token);
        var accepted = await Wire.ReadAsync<RemoteResponse>(slow.GetStream(), timeout.Token);
        check(accepted.Ok, "慢上传获得接收许可");
        await slow.GetStream().WriteAsync(bytes.AsMemory(0, 1), timeout.Token);
        bool independentWrite = false;
        try
        {
            using var writeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            independentWrite = (await client.CallAsync(new("mkdir", "unrelated"), writeTimeout.Token)).Ok;
        }
        catch (OperationCanceledException) { }
        finally { slow.Dispose(); }
        check(independentWrite && Directory.Exists(Path.Combine(root, "unrelated")), "慢上传接收期间无关写操作可完成");
        async Task<TcpClient> BeginAsync(byte[] content)
        {
            var peer = new TcpClient();
            try
            {
                await peer.ConnectAsync("127.0.0.1", server.Port);
                await Wire.WriteAsync(peer.GetStream(), new RemoteRequest("upload", "same.bin", Length: content.Length,
                    Sha256: Convert.ToHexString(SHA256.HashData(content))), timeout.Token);
                if (!(await Wire.ReadAsync<RemoteResponse>(peer.GetStream(), timeout.Token)).Ok) throw new Exception("并发上传未被接收");
                return peer;
            }
            catch { peer.Dispose(); throw; }
        }
        byte[] winningBytes = [5, 6, 7, 8];
        using var winner = await BeginAsync(winningBytes);
        using var conflict = await BeginAsync(bytes);
        await winner.GetStream().WriteAsync(winningBytes, timeout.Token);
        var firstCommit = await Wire.ReadAsync<RemoteResponse>(winner.GetStream(), timeout.Token);
        await conflict.GetStream().WriteAsync(bytes, timeout.Token);
        var secondCommit = await Wire.ReadAsync<RemoteResponse>(conflict.GetStream(), timeout.Token);
        check(firstCommit.Ok && !secondCommit.Ok && File.ReadAllBytes(Path.Combine(root, "same.bin")).SequenceEqual(winningBytes),
            "同名并发上传提交时重新检查且不覆盖先完成的文件");
        check(!Directory.EnumerateFiles(root, ".remote-upload-*").Any(), "慢上传中断及并发提交冲突均清理暂存文件");
        await CheckReportAsync(testRoot, check);
        await CheckLegacyStatisticsAsync(check);
    }

    private static void CheckDirectorySnapshots(Action<bool, string> check)
    {
        var now = DateTime.UtcNow;
        var stamp = now;
        int reads = 0;
        RemoteEntry[] Load(string path, CancellationToken ct)
        { reads++; return [new(path, path, false, 1, now, now)]; }
        var cache = new DirectorySnapshotCache(Load, _ => stamp, () => now);
        cache.Get("dir", false)[0].AnnotationStatus = "外部修改";
        check(cache.Get("dir", true)[0].AnnotationStatus == "" && reads == 1, "翻页复用目录快照且返回独立条目");
        stamp = stamp.AddSeconds(1);
        cache.Get("dir", true);
        check(reads == 2, "目录修改时间变化使快照失效");
        cache.Get("dir", false);
        check(reads == 3, "首屏主动刷新必须重新扫描");
        now = now.AddSeconds(11);
        cache.Get("dir", true);
        check(reads == 4, "目录快照到期后重新扫描");
        cache.Invalidate(); cache.Get("dir", true);
        check(reads == 5, "本机写操作可主动清除快照");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        try { cache.Get("dir", true, canceled.Token); throw new Exception("已取消请求应停止"); }
        catch (OperationCanceledException) { }
        check(reads == 5, "取消的分页请求不启动扫描");

        int boundedReads = 0;
        var bounded = new DirectorySnapshotCache((path, _) => { boundedReads++; return Load(path, default); }, _ => stamp, () => now, 2, 2);
        bounded.Get("A", false); now = now.AddMilliseconds(1);
        bounded.Get("B", false); now = now.AddMilliseconds(1);
        bounded.Get("A", true); now = now.AddMilliseconds(1);
        bounded.Get("C", false); now = now.AddMilliseconds(1);
        bounded.Get("B", true);
        check(boundedReads == 4, "目录缓存有界并按最近访问淘汰");
        int oversizedReads = 0;
        var oversized = new DirectorySnapshotCache((path, _) => { oversizedReads++; return [Load(path, default)[0], Load(path, default)[0]]; }, _ => stamp,
            maxEntries: 1);
        oversized.Get("large", false); oversized.Get("large", true);
        check(oversizedReads == 2, "超过总条目上限的目录不进入缓存");
        int failedReads = 0;
        var recovering = new DirectorySnapshotCache((path, _) => ++failedReads == 1 ? throw new IOException("暂时失败") : Load(path, default), _ => stamp);
        try { recovering.Get("retry", false); throw new Exception("首次扫描应失败"); } catch (IOException) { }
        recovering.Get("retry", true);
        check(failedReads == 2, "失败的目录扫描不会被缓存");
    }

    private static async Task CheckReportAsync(string testRoot, Action<bool, string> check)
    {
        string root = Path.Combine(testRoot, "report-performance");
        Directory.CreateDirectory(root);
        var repository = new StatisticsRepository(new JsonAnnotationRepository(Path.Combine(testRoot, "report-performance.json")));
        var day = new DateTime(2026, 12, 1);
        await repository.SaveAsync(new("DS616/A6/SaveImages/20261201/181_3", "A6", "DS616", day, "181_3", "图像模糊", "复核", "", "Alice", day));
        await repository.SaveAsync(new("A7/20261202/182_3", "A7", "AR7000", day.AddDays(1), "182_3", "其他", "复核", "", "Bob", day.AddDays(1)));
        await using var server = new RemoteFileService(root, repository);
        server.Start(0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var client = new RemoteFileClient("127.0.0.1", server.Port);
        var rows = await client.GetAnnotationReportAsync(day, day.AddDays(1), "", ct: timeout.Token,
            filter: new("616", "181_", "alice", "模糊"));
        check(rows.Length == 1 && rows[0].Operator == "Alice", "服务端在传输前执行报表筛选并兼容 616");
        var statistics = await client.GetAnnotationStatisticsAsync(day, day.AddDays(1), timeout.Token);
        check(statistics.Single().Annotated == 2 && repository.RangeReads == 1 && repository.DailyReads == 0
            && repository.EndExclusive == day.AddDays(2), "范围统计一次仓储调用且结束日期为次日开区间");
    }

    private static async Task CheckLegacyStatisticsAsync(Action<bool, string> check)
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port, ranges = 0, days = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serve = Task.Run(async () =>
        {
            for (int i = 0; i < 5; i++)
            {
                using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
                var request = await Wire.ReadAsync<RemoteRequest>(peer.GetStream(), timeout.Token);
                RemoteResponse response;
                if (request.Command == "annotation-statistics-range") { ranges++; response = new(false, "未知的文件管理命令"); }
                else { days++; response = new(true) { AnnotationStatistics = [new("616", 1, 2)] }; }
                await Wire.WriteAsync(peer.GetStream(), response, timeout.Token);
            }
        });
        try
        {
            var client = new RemoteFileClient("127.0.0.1", port);
            var start = new DateTime(2026, 12, 1);
            var first = await client.GetAnnotationStatisticsAsync(start, start.AddDays(1), timeout.Token);
            var second = await client.GetAnnotationStatisticsAsync(start, start.AddDays(1), timeout.Token);
            await serve;
            check(first.Single() == new RemoteAnnotationStatistics("616", 2, 4) && second.SequenceEqual(first) && ranges == 1 && days == 4,
                "旧服务端范围统计回退逐日聚合且同连接实例仅探测一次");
        }
        finally
        {
            timeout.Cancel(); listener.Stop();
            try { await serve; } catch (OperationCanceledException) { }
        }
        var failing = new TcpListener(System.Net.IPAddress.Loopback, 0); failing.Start();
        var failPort = ((System.Net.IPEndPoint)failing.LocalEndpoint).Port;
        using var failedTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var reject = Task.Run(async () =>
        {
            using var peer = await failing.AcceptTcpClientAsync(failedTimeout.Token);
            await Wire.ReadAsync<RemoteRequest>(peer.GetStream(), failedTimeout.Token);
            await Wire.WriteAsync(peer.GetStream(), new RemoteResponse(false, "统计数据库故障"), failedTimeout.Token);
        });
        try
        {
            bool originalError = false;
            try { await new RemoteFileClient("127.0.0.1", failPort).GetAnnotationStatisticsAsync(DateTime.Today, DateTime.Today, failedTimeout.Token); }
            catch (IOException ex) when (ex.Message == "统计数据库故障") { originalError = true; }
            check(originalError, "范围统计实际故障不得误判旧服务端并回退逐日请求");
        }
        finally
        {
            failedTimeout.Cancel(); failing.Stop();
            try { await reject; } catch (OperationCanceledException) { }
        }
    }

    private sealed class StatisticsRepository(JsonAnnotationRepository inner) : IAnnotationRepository, IAnnotationStatisticsRepository, IAnnotationStatisticsRangeRepository
    {
        internal int RangeReads, DailyReads;
        internal DateTime EndExclusive;
        public Task<RemoteAnnotationStatistics[]> ReadStatisticsAsync(DateTime date, CancellationToken ct)
        { DailyReads++; return Task.FromResult(new[] { new RemoteAnnotationStatistics("616", 1, 1) }); }
        public Task<RemoteAnnotationStatistics[]> ReadStatisticsAsync(DateTime start, DateTime endExclusive, CancellationToken ct)
        { RangeReads++; EndExclusive = endExclusive; int days = (endExclusive - start).Days; return Task.FromResult(new[] { new RemoteAnnotationStatistics("616", days, days) }); }
        public Task<RemoteAnnotation[]> ListAsync(string equipmentNo, DateTime date, CancellationToken ct = default, string? batch = null) => inner.ListAsync(equipmentNo, date, ct, batch);
        public IAsyncEnumerable<RemoteAnnotation> ReadReportAsync(DateTime start, DateTime endExclusive, string equipmentFilter, CancellationToken ct) => inner.ReadReportAsync(start, endExclusive, equipmentFilter, ct);
        public Task<RemoteBatchKey[]> ListAnnotatedBatchesAsync(string equipmentNo, DateTime start, DateTime end, CancellationToken ct) => inner.ListAnnotatedBatchesAsync(equipmentNo, start, end, ct);
        public Task<RemoteAnnotation> SaveAsync(RemoteAnnotation annotation, CancellationToken ct = default) => inner.SaveAsync(annotation, ct);
        public Task<RemoteAnnotation> UpdateAsync(RemoteAnnotation original, RemoteAnnotation changes, CancellationToken ct) => inner.UpdateAsync(original, changes, ct);
        public Task<int> DeleteImageAsync(string equipmentNo, DateTime date, string batch, string folderPath, string imageName, CancellationToken ct = default) => inner.DeleteImageAsync(equipmentNo, date, batch, folderPath, imageName, ct);
        public Task<RemoteDictionary> GetDictionaryAsync(CancellationToken ct = default) => inner.GetDictionaryAsync(ct);
        public Task<RemoteDictionary> AddDictionaryItemAsync(AnnotationDictionaryKind kind, string name, CancellationToken ct = default) => inner.AddDictionaryItemAsync(kind, name, ct);
    }
}
