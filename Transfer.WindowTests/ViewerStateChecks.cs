extern alias RemoteClient;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageLoader = RemoteClient::RemoteFiles.Desktop.ImageLoadingService;
using OperationState = RemoteClient::RemoteFiles.Desktop.BrowserOperationState;

internal static class ViewerStateChecks
{
    public static async Task RunAsync()
    {
        var operations = new OperationState();
        using var first = operations.TryBegin() ?? throw new Exception("无法开始操作");
        Check(operations.IsBusy && operations.TryBegin() is null, "操作必须互斥");
        operations.Cancel();
        Check(first.Token.IsCancellationRequested, "取消操作必须取消令牌");
        first.Dispose();
        using var second = operations.TryBegin() ?? throw new Exception("完成后应可重试");
        first.Dispose();
        Check(operations.IsBusy && !second.Token.IsCancellationRequested, "旧操作释放不能影响新操作");
        second.Dispose();
        Check(!operations.IsBusy, "操作完成必须解锁");

        var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
        bitmap.Freeze();
        int reads = 0;
        using var cache = new ImageLoader((_, _) => { reads++; return Task.FromResult(new byte[1]); }, _ => bitmap, 32);
        await cache.GetAsync("A"); await cache.GetAsync("B"); await cache.GetAsync("A"); await cache.GetAsync("C");
        Check(reads == 3 && cache.CachedBytes == 32 && !cache.TryGetCached("B", out _) && cache.TryGetCached("A", out _), "LRU 淘汰及缓存命中");

        var prefetch = new TaskCompletionSource<byte[]>();
        CancellationToken prefetchToken = default;
        int prefetchReads = 0;
        using var shared = new ImageLoader((_, token) => { prefetchReads++; prefetchToken = token; return prefetch.Task; }, _ => bitmap);
        shared.Prefetch(["next"]);
        using var waiting = new CancellationTokenSource();
        var canceledWaiter = shared.GetAsync("next", waiting.Token);
        waiting.Cancel();
        try { await canceledWaiter; throw new Exception("已取消等待不应完成"); }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested) { }
        Check(!prefetchToken.IsCancellationRequested, "取消等待不能取消共享预取");
        var joined = shared.GetAsync("next");
        prefetch.SetResult([1]);
        Check(ReferenceEquals(await joined, bitmap) && prefetchReads == 1, "前台应复用预取请求");
        int oversizedReads = 0;
        using var oversized = new ImageLoader((_, _) => { oversizedReads++; return Task.FromResult(new byte[1]); }, _ => bitmap, 8);
        oversized.Prefetch(["large"]);
        await oversized.GetAsync("large");
        await oversized.GetAsync("large");
        Check(oversized.CachedBytes == 0 && oversizedReads == 2, "超限预取不能通过已完成任务绕过缓存淘汰");

        var late = new TaskCompletionSource<byte[]>();
        using var closing = new ImageLoader((_, _) => late.Task, _ => bitmap);
        var pending = closing.GetAsync("closed");
        closing.Dispose();
        late.SetResult([1]);
        try { await pending; throw new Exception("释放后不应完成读取"); }
        catch (OperationCanceledException) { }
        Check(closing.CachedBytes == 0 && !closing.TryGetCached("closed", out _), "释放后不能回填缓存");
        var lateFailure = new TaskCompletionSource<byte[]>();
        using var canceledFailure = new ImageLoader((_, _) => lateFailure.Task, _ => bitmap);
        using var cancelFailure = new CancellationTokenSource();
        var failedRead = canceledFailure.GetAsync("old", cancelFailure.Token);
        cancelFailure.Cancel();
        lateFailure.SetException(new InvalidOperationException("旧图片迟到故障"));
        try { await failedRead; throw new Exception("已取消读取不应成功"); }
        catch (OperationCanceledException) when (cancelFailure.IsCancellationRequested) { }
        Console.WriteLine("通过：无窗口操作互斥、取消、重复释放、图片 LRU、预取复用及关闭检查");
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
