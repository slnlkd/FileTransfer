using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace RemoteFiles.Desktop;

/// <summary>
/// 构建并管理 ImageViewer 标注模式下的左侧图片列表与“仅看已标注”筛选侧栏。
/// </summary>
internal sealed class ImageAnnotationSidebar
{
    private readonly ListCollectionView visibleImages;
    private readonly CheckBox filter;
    private readonly TextBlock empty;
    public Border View { get; }
    public ListBox List { get; }
    public bool OnlyAnnotated => filter.IsChecked == true;
    public event EventHandler? OnlyAnnotatedChanged;

    public ImageAnnotationSidebar(
        FrameworkElement owner,
        ObservableCollection<ImageThumbItem> thumbs,
        Brush surface,
        Brush line,
        Brush muted,
        ColumnDefinition column)
    {
        visibleImages = new ListCollectionView(thumbs);
        var list = new ListBox
        {
            ItemsSource = visibleImages,
            IsSynchronizedWithCurrentItem = false,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 2, 6, 6),
            ItemTemplate = ImageViewerTemplates.BuildAnnotationItemTemplate(owner),
            ItemContainerStyle = ImageViewerTemplates.BuildAnnotationItemStyle(owner)
        };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        List = list;

        var head = new Grid { Height = 42 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock
        {
            Text = "图片列表",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        int annotatedCount = thumbs.Count(item => item.Annotated);
        var count = new TextBlock
        {
            Text = $"已标注 {annotatedCount} / {thumbs.Count} 张",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Foreground = muted
        };
        if (annotatedCount > 0)
            count.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        head.Children.Add(title);
        Grid.SetColumn(count, 1);
        head.Children.Add(count);
        var toggle = ImageViewerChrome.CreateIconButton(owner, "IconChevronGeometry", "折叠图片列表", out var chevron);
        toggle.Margin = new Thickness(0, 0, 4, 0);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        var rotation = new RotateTransform(90);
        GridLength expandedWidth = column.Width;
        chevron.RenderTransform = rotation;
        filter = new CheckBox { Content = "仅看已标注", Margin = new Thickness(12, 0, 12, 8) };
        empty = new TextBlock
        {
            Text = "本批次暂无已标注图片",
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 8, 12, 0),
            Visibility = Visibility.Collapsed
        };
        filter.Click += (_, _) => OnlyAnnotatedChanged?.Invoke(this, EventArgs.Empty);
        System.Windows.Automation.AutomationProperties.SetName(toggle, "折叠图片列表");
        toggle.Click += (_, _) =>
        {
            bool expand = list.Visibility == Visibility.Collapsed;
            column.Width = expand ? expandedWidth : new GridLength(40);
            list.Visibility = title.Visibility = count.Visibility = filter.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            empty.Visibility = expand && visibleImages.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            rotation.Angle = expand ? 90 : -90;
            string action = expand ? "折叠图片列表" : "展开图片列表";
            toggle.ToolTip = action;
            System.Windows.Automation.AutomationProperties.SetName(toggle, action);
            if (expand && list.SelectedItem is { } selected) list.ScrollIntoView(selected);
        };
        Grid.SetColumn(toggle, 2);
        head.Children.Add(toggle);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(filter, Dock.Top);
        DockPanel.SetDock(empty, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(filter);
        root.Children.Add(empty);
        root.Children.Add(list);
        View = new Border
        {
            Background = surface,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)owner.FindResource("PanelCornerRadius"),
            Child = root
        };
    }

    public void RestoreFilter(bool enabled) => filter.IsChecked = enabled;

    public void ApplyFilter(bool enabled)
    {
        filter.IsChecked = enabled;
        visibleImages.Filter = enabled ? item => ((ImageThumbItem)item).Annotated : null;
        empty.Visibility = visibleImages.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }
}
