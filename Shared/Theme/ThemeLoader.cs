using System.Windows;
using Transfer.Desktop;

namespace RemoteFiles.Desktop;

internal static class ThemeLoader
{
    // 共享查看器和弹窗也由服务端编译，保留服务端原有主题。
    public static void ApplyClientPalette(Window window)
    {
#if REMOTE_FILES_CLIENT
        ThemeManager.ApplyFiles(window, standalone: true);
#endif
    }

    public static void Apply(Window window)
    {
        string assembly = typeof(ThemeLoader).Assembly.GetName().Name!;
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Theme/Controls.xaml", UriKind.Absolute)
        });
        ApplyClientPalette(window);
    }
}
