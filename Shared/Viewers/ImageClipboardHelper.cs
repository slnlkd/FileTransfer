using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 负责将远程图片下载到临时缓存并同时以图像与文件双格式写入剪贴板。
/// </summary>
internal static class ImageClipboardHelper
{
    public static async Task CopyImageAsync(RemoteFileClient client, RemoteEntry entry, CancellationToken ct)
    {
        string file = await PrepareImageFileAsync(client, entry, ct);
        var bitmap = await Task.Run(() =>
        {
            using var stream = File.OpenRead(file);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            // 独立像素源可由 WPF 正确序列化为剪贴板 DIB，避免解码帧延迟导出失败。
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int stride = checked(converted.PixelWidth * 4);
            var pixels = new byte[checked(stride * converted.PixelHeight)];
            converted.CopyPixels(pixels, stride, 0);
            var result = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight,
                converted.DpiX, converted.DpiY, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }, ct);
        ct.ThrowIfCancellationRequested();
        var data = new DataObject();
        data.SetImage(bitmap);
        data.SetFileDropList(new StringCollection { file });
        Clipboard.SetDataObject(data, true);
    }

    private static async Task<string> PrepareImageFileAsync(RemoteFileClient client, RemoteEntry entry, CancellationToken ct)
    {
        string root = Path.Combine(AppContext.BaseDirectory, "ImageCache");
        Directory.CreateDirectory(root);
        foreach (string directory in Directory.GetDirectories(root))
        {
            try
            {
                if (!Path.GetFullPath(directory).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                if (Directory.GetLastWriteTimeUtc(directory) < DateTime.UtcNow.AddDays(-7)) Directory.Delete(directory, true);
            }
            catch (Exception ex) { Log.Debug(ex, "清理旧图片缓存失败；路径 {ImageCache}", directory); }
        }
        string session = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(session);
        string file = Path.Combine(session, Path.GetFileName(entry.Name));
        await client.DownloadFileAsync(entry.Path, file, ct: ct);
        ct.ThrowIfCancellationRequested();
        return file;
    }
}
