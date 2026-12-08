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
    private readonly Dictionary<string, BitmapSource> cache = new(StringComparer.OrdinalIgnoreCase);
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
        int maxConcurrency = 2)
    {
        this.readImage = readImage ?? throw new ArgumentNullException(nameof(readImage));
        this.decodeThumb = decodeThumb ?? DecodeThumb;
        slots = new SemaphoreSlim(Math.Max(1, maxConcurrency));
    }

    public bool TryGetCached(string path, out BitmapSource? bitmap) =>
        cache.TryGetValue(path, out bitmap);

    public void SetCached(string path, BitmapSource bitmap)
    {
        if (!disposed) cache[path] = bitmap;
    }

    public bool TryBeginLoad(string path) =>
        !disposed && loading.Add(path);

    public async Task<BitmapSource?> LoadAsync(string path)
    {
        if (disposed) return null;
        var token = lifetime.Token;
        activeLoads++;
        try
        {
            await slots.WaitAsync(token);
            try
            {
                if (cache.TryGetValue(path, out var existing))
                    return existing;
                byte[] bytes = await readImage(path, token);
                token.ThrowIfCancellationRequested();
                var bitmap = await Task.Run(() => decodeThumb(bytes), token);
                if (token.IsCancellationRequested || disposed)
                    return null;
                cache[path] = bitmap;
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
        return bitmap;
    }

    public static BitmapSource CreateThumb(BitmapSource source)
    {
        double scale = Math.Min(1.0, Math.Min(160.0 / Math.Max(1, source.PixelWidth), 120.0 / Math.Max(1, source.PixelHeight)));
        if (scale >= 0.99) return source;
        var thumb = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(scale, scale));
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
            cache.Clear();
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
