using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 负责构建远程浏览器的文件与目录上下文菜单。
/// </summary>
internal static class BrowserMenuHelper
{
    public static MenuItem CreateMenuItem(FrameworkElement owner, string header, string geometryKey)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)owner.FindResource(geometryKey),
            Style = (Style)owner.FindResource("SmallIconGlyph")
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
        return new MenuItem { Header = header, Icon = icon };
    }

    public static ContextMenu BuildContextMenu(
        FrameworkElement owner,
        RemoteEntry entry,
        bool showCopyShortcut,
        Func<Task> onCopyAsync,
        bool canAnnotate,
        Func<bool> getCanOpenAnnotation,
        Func<Task> onAnnotateAsync,
        Func<Task> onDeleteAsync)
    {
        var menu = new ContextMenu();
        var separatorStyle = (Style)owner.FindResource("FileMenuSeparator");
        var copy = CreateMenuItem(owner, "复制", "IconRestoreGeometry");
        if (showCopyShortcut) copy.InputGestureText = "Ctrl+C";
        copy.Click += async (_, _) => await onCopyAsync();
        menu.Items.Add(copy);

        if (canAnnotate)
        {
            menu.Items.Add(new Separator { Style = separatorStyle });
            var annotate = CreateMenuItem(owner, "标注", "BrowserAnnotateGeometry");
            menu.Opened += (_, _) => annotate.IsEnabled = getCanOpenAnnotation();
            annotate.Click += async (_, _) => await onAnnotateAsync();
            menu.Items.Add(annotate);
        }

        if (!entry.IsDirectory)
        {
            menu.Items.Add(new Separator { Style = separatorStyle });
            var delete = CreateMenuItem(owner, "删除服务端文件…", "BrowserDeleteGeometry");
            delete.Click += async (_, _) => await onDeleteAsync();
            menu.Items.Add(delete);
        }
        return menu;
    }
}
