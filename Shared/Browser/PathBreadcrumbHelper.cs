using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RemoteFiles.Desktop;

/// <summary>
/// 负责远程浏览器顶部面包屑路径栏的构建与未连接状态展示。
/// </summary>
internal static class PathBreadcrumbHelper
{
    public static void ShowDisconnected(Panel container, Brush mutedBrush)
    {
        container.Children.Clear();
        container.Children.Add(new TextBlock
        {
            Text = "尚未连接",
            FontSize = 12,
            Foreground = mutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        container.ToolTip = null;
    }

    public static string Render(
        FrameworkElement owner,
        Panel container,
        string rootName,
        string directory,
        string host,
        int port,
        Brush subtleBrush,
        Func<string, bool, Task> navigateAsync)
    {
        container.Children.Clear();
        string formattedHost = host.Contains(':') ? $"[{host.Trim('[', ']')}]" : host;
        AddSegment(owner, container, rootName, "", directory.Length == 0, subtleBrush, navigateAsync);
        if (directory.Length > 0)
        {
            string path = "";
            string[] parts = directory.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                path = path.Length == 0 ? parts[i] : path + "/" + parts[i];
                AddSegment(owner, container, parts[i], path, i == parts.Length - 1, subtleBrush, navigateAsync);
            }
        }
        string fullPath = $"{formattedHost}:{port}/{rootName}" + (directory.Length == 0 ? "" : "/" + directory);
        container.ToolTip = fullPath;
        return fullPath;
    }

    private static void AddSegment(
        FrameworkElement owner,
        Panel container,
        string label,
        string path,
        bool current,
        Brush subtleBrush,
        Func<string, bool, Task> navigateAsync)
    {
        if (container.Children.Count > 0)
        {
            container.Children.Add(new TextBlock
            {
                Text = "›",
                FontSize = 15,
                Margin = new Thickness(2, 0, 2, 0),
                Foreground = subtleBrush,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        var button = new Button
        {
            Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 },
            Style = owner.TryFindResource("GhostButton") as Style,
            Padding = new Thickness(5, 0, 5, 0),
            MinHeight = 24,
            FontSize = 12,
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            ToolTip = path.Length == 0 ? "共享根目录" : path
        };
        if (Transfer.Desktop.ThemeManager.GetFilesStyle(owner))
        {
            button.SetResourceReference(Control.FontSizeProperty, "FilesBodySize");
            button.MinHeight = 30;
            button.Padding = new Thickness(8, 0, 8, 0);
        }
        if (current) button.SetResourceReference(Control.ForegroundProperty, "InkBrush");
        button.Click += async (_, _) => await navigateAsync(path, path.Length == 0);
        container.Children.Add(button);
    }
}
