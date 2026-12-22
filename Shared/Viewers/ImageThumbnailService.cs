using System.IO;
using System.Windows.Media.Imaging;
using Serilog;

namespace RemoteFiles.Desktop;

/// <summary>
/// 管理图片浏览器缩略图的并发加载、去重与缓存。
/// </summary>
public sealed class ImageThumbnailService : IDisposable
{
    private readonly Func<string, CancellationToken, Task<byte[]>> readImage;
    private readonly Func<byte[], BitmapSource> decodeThumb;
    private sealed record Entry(BitmapSource Bitmap, LinkedListNode<string> Node, Action? Release);
    private readonly Dictionary<string, Entry> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> order = new();
    private readonly int capacity;
    private readonly HashSet<string> loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim slots;
    private readonly CancellationTokenSource lifetime = new();
    private int activeLoads;
    private bool disposed;
    private bool canceling;

    // 调用和完成回调由所属窗口的 UI 上下文串行执行。

    public ImageThumbnailService(
        Func<string, CancellationToken, Task<byte[]>> readImage,
        Func<byte[], BitmapSource>? decodeThumb = null,
        int maxConcurrency = 2, int capacity = 96)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        this.capacity = capacity;
        this.readImage = readImage ?? throw new ArgumentNullException(nameof(readImage));
        this.decodeThumb = decodeThumb ?? DecodeThumb;
        slots = new SemaphoreSlim(Math.Max(1, maxConcurrency));
    }

    public bool TryGetCached(string path, out BitmapSource? bitmap)
    {
        if (!cache.TryGetValue(path, out var entry)) { bitmap = null; return false; }
        order.Remove(entry.Node);
        order.AddFirst(entry.Node);
        bitmap = entry.Bitmap;
        return true;
    }

    public void SetCached(string path, BitmapSource bitmap, Action? release = null)
    {
        if (disposed) return;
        if (cache.Remove(path, out var previous)) order.Remove(previous.Node);
        cache[path] = new(bitmap, order.AddFirst(path), release);
        if (order.Count > capacity && cache.Remove(order.Last!.Value, out var oldest))
        {
            order.RemoveLast();
            oldest.Release?.Invoke();
        }
    }

    public bool TryBeginLoad(string path) =>
        !disposed && loading.Add(path);

    public async Task<BitmapSource?> LoadAsync(string path, Action? release = null)
    {
        if (disposed) return null;
        var token = lifetime.Token;
        activeLoads++;
        try
        {
            await slots.WaitAsync(token);
            try
            {
                // 等待取消和槽位释放可能同时完成，拿到槽位后仍需确认窗口存活。
                token.ThrowIfCancellationRequested();
                if (TryGetCached(path, out var existing))
                    return existing;
                byte[] bytes = await readImage(path, token);
                token.ThrowIfCancellationRequested();
                var bitmap = await Task.Run(() => decodeThumb(bytes), token);
                if (token.IsCancellationRequested || disposed)
                    return null;
                SetCached(path, bitmap, release);
                return bitmap;
            }
            finally { slots.Release(); }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "缩略图加载失败；路径 {Path}", path);
            throw;
        }
        finally
        {
            loading.Remove(path);
            activeLoads--;
            ReleaseResourcesIfIdle();
        }
    }

    public static BitmapSource DecodeThumb(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        int target = Math.Max(1, (int)Math.Ceiling(120.0 * frame.PixelWidth / Math.Max(1, frame.PixelHeight)));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = new MemoryStream(bytes);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (frame.PixelWidth >= frame.PixelHeight) bitmap.DecodePixelWidth = Math.Min(160, frame.PixelWidth);
        else bitmap.DecodePixelWidth = Math.Min(target, frame.PixelWidth);
        bitmap.EndInit();
        bitmap.Freeze();
        return CopyPixels(bitmap);
    }

    public static BitmapSource CreateThumb(BitmapSource source)
    {
        double scale = Math.Min(1.0, Math.Min(160.0 / Math.Max(1, source.PixelWidth), 120.0 / Math.Max(1, source.PixelHeight)));
        return CopyPixels(scale >= 1 ? source : new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(scale, scale)));
    }

    // 切断 TransformedBitmap.Source 及 BitmapImage.StreamSource 对大图与压缩字节的引用。
    private static BitmapSource CopyPixels(BitmapSource source)
    {
        int stride = (source.PixelWidth * source.Format.BitsPerPixel + 7) / 8;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        var thumb = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
            source.Format, source.Palette, pixels, stride);
        thumb.Freeze();
        return thumb;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        canceling = true;
        try { lifetime.Cancel(); }
        finally
        {
            canceling = false;
            foreach (var entry in cache.Values) entry.Release?.Invoke();
            cache.Clear();
            order.Clear();
            loading.Clear();
            ReleaseResourcesIfIdle();
        }
    }

    private void ReleaseResourcesIfIdle()
    {
        if (!disposed || canceling || activeLoads != 0) return;
        // 先让持有槽位的任务完成 finally/Release，再释放信号量和令牌源。
        slots.Dispose();
        lifetime.Dispose();
    }
}
