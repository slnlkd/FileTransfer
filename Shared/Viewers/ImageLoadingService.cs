using System.Windows.Media.Imaging;
using System.IO;
using Serilog;

namespace RemoteFiles.Desktop;

public sealed class ImageLoadingService : IDisposable
{
    private readonly Func<string, CancellationToken, Task<byte[]>> read;
    private readonly Func<byte[], BitmapSource> decode;
    private readonly long cacheLimit;
    private readonly Dictionary<string, (BitmapSource Bitmap, LinkedListNode<string> Node)> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> order = new();
    private readonly CancellationTokenSource lifetime = new();
    private sealed class PrefetchWork(string path)
    {
        internal string Path { get; } = path;
        internal TaskCompletionSource<BitmapSource?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private PrefetchWork? prefetch;
    private bool disposed;

    /// <summary>调用和缓存状态由 UI 上下文串行驱动；解码在线程池执行并返回冻结图像。</summary>
    public ImageLoadingService(Func<string, CancellationToken, Task<byte[]>> read, Func<byte[], BitmapSource>? decode = null,
        long cacheLimit = 200L * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cacheLimit);
        this.read = read;
        this.decode = decode ?? Decode;
        this.cacheLimit = cacheLimit;
    }
    public long CachedBytes { get; private set; }

    public async Task<BitmapSource> GetAsync(string path, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, ct);
        var token = request.Token;
        token.ThrowIfCancellationRequested();
        if (cache.TryGetValue(path, out var cached))
        {
            order.Remove(cached.Node); order.AddFirst(cached.Node);
            return cached.Bitmap;
        }
        if (prefetch is { } work && string.Equals(work.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            var bitmap = await work.Completion.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (bitmap is not null) return bitmap;
        }
        try { return await ReadAsync(path, token); }
        catch (Exception ex) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException("图片读取已取消。", ex, token);
        }
    }

    public void Prefetch(IEnumerable<string> candidates)
    {
        if (disposed || prefetch is not null) return;
        foreach (string path in candidates)
        {
            if (cache.ContainsKey(path)) continue;
            var work = prefetch = new(path);
            _ = PrefetchAsync(work, lifetime.Token);
            return;
        }
    }

    public bool TryGetCached(string path, out BitmapSource bitmap)
    {
        if (cache.TryGetValue(path, out var cached)) { bitmap = cached.Bitmap; return true; }
        bitmap = null!;
        return false;
    }

    private async Task<BitmapSource> ReadAsync(string path, CancellationToken token)
    {
        byte[] bytes = await read(path, token);
        token.ThrowIfCancellationRequested();
        var bitmap = await Task.Run(() => decode(bytes), token);
        token.ThrowIfCancellationRequested();
        if (cache.Remove(path, out var old)) { order.Remove(old.Node); CachedBytes -= Estimate(old.Bitmap); }
        cache[path] = (bitmap, order.AddFirst(path));
        CachedBytes += Estimate(bitmap);
        while (CachedBytes > cacheLimit && order.Last is { } oldest)
        {
            order.RemoveLast();
            if (cache.Remove(oldest.Value, out var removed)) CachedBytes -= Estimate(removed.Bitmap);
        }
        return bitmap;
    }

    private async Task PrefetchAsync(PrefetchWork work, CancellationToken token)
    {
        try { work.Completion.TrySetResult(await ReadAsync(work.Path, token)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { work.Completion.TrySetResult(null); }
        catch (Exception ex)
        {
            Log.Debug(ex, "图片预取失败；路径 {RemotePath}", work.Path);
            work.Completion.TrySetResult(null);
        }
        finally { if (ReferenceEquals(prefetch, work)) prefetch = null; }
    }

    private static long Estimate(BitmapSource bitmap) => bitmap.PixelWidth * (long)bitmap.PixelHeight * 4;
    private static BitmapSource Decode(byte[] bytes)
    {
        using var probe = new MemoryStream(bytes, writable: false);
        var decoder = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        int width = decoder.Frames[0].PixelWidth;
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 2400) bitmap.DecodePixelWidth = 2400;
        bitmap.StreamSource = stream;
        bitmap.EndInit(); bitmap.Freeze();
        return bitmap;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel(); lifetime.Dispose();
        cache.Clear(); order.Clear(); CachedBytes = 0;
        prefetch = null;
    }
}
