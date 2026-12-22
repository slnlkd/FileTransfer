using System.IO;
using System.Windows.Media.Imaging;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>只存活于一个会话的一次批次预览。释放后即使读取方忽略取消，也不接收结果。</summary>
internal sealed class NgBatchPreview : IDisposable
{
    private static readonly SemaphoreSlim ReadSlots = new(2, 2);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<string, CancellationToken, Task<byte[]>> read;
    private readonly Func<CancellationToken, Task<RemoteAnnotation?>>? preferredAnnotation;
    private CancellationTokenSource? fullLoad;
    private bool preferredResolved;
    private string? preferredName;
    public int Reads { get; private set; }
    public long BytesRead { get; private set; }
    public CancellationToken Token { get; }
    public string Path { get; }
    public int Session { get; }
    public RemoteEntry[] Images { get; private set; } = [];
    public RemoteAnnotation? PreferredAnnotation { get; private set; }

    public NgBatchPreview(string path, int session, Func<string, CancellationToken, Task<byte[]>> read,
        Func<CancellationToken, Task<RemoteAnnotation?>>? preferredAnnotation = null)
    {
        Path = path;
        Session = session;
        Token = lifetime.Token;
        this.read = read;
        this.preferredAnnotation = preferredAnnotation;
    }

    public async Task LoadAsync(Func<string, CancellationToken, Task<RemoteEntry[]>> list)
    {
        var entries = await list(Path, Token);
        Token.ThrowIfCancellationRequested();
        SetImages(entries.Where(e => e.IsImage).OrderBy(e => e.CreatedUtc)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public void SetImages(RemoteEntry[] images)
    {
        Token.ThrowIfCancellationRequested();
        Images = images;
    }

    internal async Task EnsurePreferredAsync()
    {
        if (preferredResolved) return;
        preferredResolved = true;
        if (preferredAnnotation is null) return;
        try
        {
            var annotation = await preferredAnnotation(Token);
            if (!Token.IsCancellationRequested)
            {
                PreferredAnnotation = annotation;
                preferredName = annotation?.ImageName;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Debug(ex, "读取 NG 批次标注信息失败"); }
    }

    public RemoteEntry? PreferredEntry
    {
        get
        {
            if (!string.IsNullOrEmpty(preferredName))
            {
                var annotated = Images.FirstOrDefault(entry =>
                    string.Equals(entry.Name, preferredName, StringComparison.OrdinalIgnoreCase));
                if (annotated is not null) return annotated;
            }
            return Images.FirstOrDefault();
        }
    }

    public async Task<BitmapSource?> ShowFullAsync(string path)
    {
        if (Token.IsCancellationRequested) return null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var previous = Interlocked.Exchange(ref fullLoad, request);
        previous?.Cancel();
        bool acquired = false;
        try
        {
            await ReadSlots.WaitAsync(request.Token);
            acquired = true;
            request.Token.ThrowIfCancellationRequested();
            Reads++;
            var bytes = await read(path, request.Token);
            BytesRead += bytes.LongLength;
            request.Token.ThrowIfCancellationRequested();
            return await Task.Run(() => DecodeFull(bytes), request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return null; }
        finally
        {
            if (acquired) ReadSlots.Release();
            if (ReferenceEquals(fullLoad, request)) fullLoad = null;
        }
    }

    private static BitmapSource DecodeFull(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose()
    {
        if (Token.IsCancellationRequested) return;
        lifetime.Cancel();
        fullLoad?.Cancel();
        lifetime.Dispose();
        Images = [];
    }
}
