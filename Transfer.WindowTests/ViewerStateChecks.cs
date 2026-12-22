extern alias RemoteClient;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageLoader = RemoteClient::RemoteFiles.Desktop.ImageLoadingService;
using ImageReads = RemoteClient::RemoteFiles.Desktop.ImageReadCache;
using NavigationState = RemoteClient::RemoteFiles.Desktop.ImageNavigationState;
using OperationState = RemoteClient::RemoteFiles.Desktop.BrowserOperationState;
using RemoteEntry = Transfer.Core.Remote.RemoteEntry;
using ThumbnailService = RemoteClient::RemoteFiles.Desktop.ImageThumbnailService;
using ZoomState = RemoteClient::RemoteFiles.Desktop.ImageZoomState;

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
        await CheckImageReadsAsync();
        using (var limited = new ThumbnailService((_, _) => Task.FromResult(new byte[1]), _ => bitmap, capacity: 2))
        {
            BitmapSource? bound = bitmap;
            limited.SetCached("a", bitmap);
            limited.SetCached("b", bitmap, () => bound = null);
            limited.TryGetCached("a", out _);
            limited.SetCached("c", bitmap);
            Check(bound is null && !limited.TryGetCached("b", out _) && limited.TryGetCached("a", out _), "缩略图淘汰应同步释放列表项");
            Check(limited.TryBeginLoad("b") && await limited.LoadAsync("b") != null, "淘汰后可按需重载");
        }
        var big = BitmapSource.Create(512, 384, 96, 96, PixelFormats.Bgra32, null, new byte[512 * 384 * 4], 512 * 4);
        var small = ThumbnailService.CreateThumb(big);
        Check(small.IsFrozen && small is not TransformedBitmap && small.PixelWidth == 160 && small.PixelHeight == 120, "缩略图应脱离大图");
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

        var entries = new[]
        {
            new RemoteEntry("a.png", "a.png", false, 1, DateTime.UtcNow, DateTime.UtcNow),
            new RemoteEntry("b.png", "b.png", false, 1, DateTime.UtcNow, DateTime.UtcNow),
            new RemoteEntry("c.png", "c.png", false, 1, DateTime.UtcNow, DateTime.UtcNow)
        };
        var nav = new NavigationState(entries, 0);
        Check(nav.CurrentIndex == 0 && nav.HasImages && nav.FindAdjacentIndex(1, _ => false) == 1, "默认按顺序导航");
        Check(!nav.CanMovePrevious(_ => false) && nav.CanMoveNext(_ => false), "首张不可向前、可向后");
        nav.OnlyAnnotated = true;
        Check(nav.FindAdjacentIndex(1, i => i == 2) == 2, "仅看已标注应跳过未标注项");
        Check(nav.FindAdjacentIndex(1, _ => false) == -1, "无已标注项时返回 -1");
        Check(!nav.TrySetIndex(-1) && !nav.TrySetIndex(0) && nav.TrySetIndex(2) && nav.CurrentIndex == 2, "索引设置应校验边界与变更");

        int thumbReads = 0;
        using var thumbService = new ThumbnailService((_, _) => { thumbReads++; return Task.FromResult(new byte[1]); }, _ => bitmap);
        Check(thumbService.TryBeginLoad("t.png") && !thumbService.TryBeginLoad("t.png"), "缩略图加载应去重");
        var loadedThumb = await thumbService.LoadAsync("t.png");
        Check(loadedThumb is not null && thumbReads == 1 && thumbService.TryGetCached("t.png", out _), "缩略图加载后应命中缓存");
        thumbService.Dispose();
        Check(!thumbService.TryBeginLoad("t2.png"), "释放后不应再开始缩略图加载");
        await CheckThumbnailCloseAsync(bitmap);

        var zoom = new ZoomState();
        Check(zoom.Zoom == 1.0 && zoom.FitMode && zoom.FormatPercent() == "100%", "缩放初始状态应为 100% 适应窗口");
        zoom.SetZoom(10.0, false);
        Check(zoom.Zoom == ZoomState.MaxZoom && !zoom.FitMode, "缩放应限制在最大边界");
        Check(Math.Abs(ZoomState.CalculateFitZoom(400, 300, 800, 600) - 0.5) < 0.001, "适应窗口缩放比例计算");
        Check(ZoomState.TryParsePercent("150%", out var parsed) && Math.Abs(parsed - 1.5) < 0.001, "百分比解析");
        Check(ZoomState.TryParsePercent("0%", out parsed) && parsed == ZoomState.MinZoom, "保留小于下限比例钳制行为");
        Check(!ZoomState.TryParsePercent("NaN", out _) && !ZoomState.TryParsePercent("Infinity", out _), "非法非有限比例不能进入视图缩放");

        Console.WriteLine("通过：无窗口操作互斥、取消、重复释放、图片 LRU、预取复用、关闭、导航、缩略图及缩放状态检查");
    }

    private static async Task CheckThumbnailCloseAsync(BitmapSource bitmap)
    {
        // 反复交错取消和槽位释放，两种迟到结果都不能令排队请求访问网络。
        for (int iteration = 0; iteration < 32; iteration++)
        {
            bool failLate = iteration % 2 == 1;
            var delayed = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            int reads = 0;
            using var service = new ThumbnailService((_, _) => { reads++; return delayed.Task; }, _ => bitmap, 1);
            var active = service.LoadAsync("active.png");
            var queued = service.LoadAsync("queued.png");
            service.Dispose();
            service.Dispose();
            if (failLate) delayed.SetException(new IOException("取消后迟到的读取故障"));
            else delayed.SetResult([1]);
            Check(await active.WaitAsync(TimeSpan.FromSeconds(3)) is null, "关窗后的迟到结果或故障应被忽略");
            Check(await queued.WaitAsync(TimeSpan.FromSeconds(3)) is null && reads == 1, "关窗应取消排队加载而不访问网络");
            service.SetCached("late.png", bitmap);
            Check(!service.TryGetCached("late.png", out _) && !service.TryGetCached("active.png", out _), "关窗后不应回填缩略图缓存");
            Check(await service.LoadAsync("closed.png") is null, "关窗后直接加载应安全返回");
        }
        Console.WriteLine("通过：缩略图活动/排队任务关闭、重复释放、迟到故障隔离及禁止缓存回填");
    }
    private static async Task CheckImageReadsAsync()
    {
        int reads = 0;
        CancellationToken transport = default;
        var reply = new TaskCompletionSource<byte[]>();
        using var source = new ImageReads((_, token) => { reads++; transport = token; return reply.Task; }, 3);
        using var cancel = new CancellationTokenSource();
        var first = source.ReadAsync("a", cancel.Token);
        var joined = source.ReadAsync("a", default);
        cancel.Cancel();
        try { await first; throw new Exception("取消等待后仍返回结果"); }
        catch (OperationCanceledException) { }
        Check(!transport.IsCancellationRequested, "其他等待者仍在使用共享读取");
        reply.SetResult([1, 2]);
        Check((await joined)[0] == 1 && (await source.ReadAsync("a", default))[1] == 2 && reads == 1, "共享正在读取和近期读取的原图");
        await source.ReadAsync("b", default);
        await source.ReadAsync("a", default);
        Check(reads == 3, "超过字节预算应重新读取");
        reply = new();
        var obsolete = reply;
        using var stop = new CancellationTokenSource();
        var pending = source.ReadAsync("late", stop.Token);
        stop.Cancel();
        try { await pending; throw new Exception("已取消的读取返回结果"); }
        catch (OperationCanceledException) { }
        Check(transport.IsCancellationRequested, "所有消费者退出应取消网络请求");
        reply = new();
        var retry = source.ReadAsync("late", default);
        obsolete.SetResult([3]);
        reply.SetResult([4]);
        Check((await retry)[0] == 4 && (await source.ReadAsync("late", default))[0] == 4, "旧请求不得覆盖重试");
        reply = new();
        reply.SetException(new IOException("读取失败"));
        try { await source.ReadAsync("bad", default); throw new Exception("错误未传播"); }
        catch (IOException) { }
        reply = new();
        reply.SetResult([5]);
        Check((await source.ReadAsync("bad", default))[0] == 5, "读取失败后应可重试");
        reply = new();
        var closing = source.ReadAsync("close", default);
        source.Dispose();
        reply.SetResult([6]);
        try { await closing; throw new Exception("关闭后返回了旧图"); }
        catch (OperationCanceledException) { }
        Console.WriteLine("通过：大图和缩略图共享读取、容量、等待取消、重试和迟到结果隔离");
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
