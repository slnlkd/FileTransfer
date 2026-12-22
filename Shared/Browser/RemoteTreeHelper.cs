using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 提供远程目录树节点的查找、节点头构建与子节点增量同步辅助。
/// </summary>
internal static class RemoteTreeHelper
{
    public static TreeViewItem? FindNode(ItemCollection items, string path)
    {
        foreach (var item in items.OfType<TreeViewItem>())
        {
            if (item.Tag is RemoteEntry entry && entry.Path == path) return item;
            if (FindNode(item.Items, path) is { } child) return child;
        }
        return null;
    }

    public static FrameworkElement CreateNodeHeader(FrameworkElement owner, RemoteEntry entry, bool filesRoot = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Image
        {
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (filesRoot) icon.Source = (ImageSource)owner.FindResource("FilesDriveImage");
        else if (owner.FindResource("FileIcon") is FileIconConverter converter)
            icon.Source = converter.Convert(entry, typeof(ImageSource), null!, CultureInfo.InvariantCulture) as ImageSource;
        grid.Children.Add(icon);
        var text = new TextBlock
        {
            Text = filesRoot ? "共享目录" : entry.Name,
            FontWeight = filesRoot ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = entry.Name
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    public static void SetChildren(TreeViewItem node, IEnumerable<RemoteEntry> children, Func<RemoteEntry, TreeViewItem> makeNode)
    {
        var existing = node.Items.OfType<TreeViewItem>().Where(item => item.Tag is RemoteEntry)
            .ToDictionary(item => ((RemoteEntry)item.Tag).Path, StringComparer.Ordinal);
        var next = children.Select(child => existing.TryGetValue(child.Path, out var item) && Equals(item.Tag, child) ? item : makeNode(child)).ToArray();
        if (next.SequenceEqual(node.Items.Cast<object>())) return;
        node.Items.Clear();
        foreach (var child in next) node.Items.Add(child);
    }
}
