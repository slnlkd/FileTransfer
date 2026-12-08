using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace RemoteFiles.Desktop;

/// <summary>
/// 提供 ImageViewer 使用的缩略图与标注列表数据模板及容器样式。
/// </summary>
internal static class ImageViewerTemplates
{
    public static DataTemplate BuildAnnotationItemTemplate(FrameworkElement owner)
    {
        var root = new FrameworkElementFactory(typeof(DockPanel));
        root.SetValue(FrameworkElement.HeightProperty, 56.0);

        var thumb = new FrameworkElementFactory(typeof(Border));
        thumb.SetValue(Border.WidthProperty, 40.0);
        thumb.SetValue(Border.HeightProperty, 40.0);
        thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        thumb.SetValue(Border.MarginProperty, new Thickness(4, 0, 8, 0));
        thumb.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);
        thumb.SetValue(DockPanel.DockProperty, Dock.Left);
        thumb.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x2A, 0x30, 0x36)));
        thumb.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x36, 0x3C, 0x43)));
        thumb.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        image.SetBinding(Image.SourceProperty, new Binding(nameof(ImageThumbItem.Thumbnail)));
        thumb.AppendChild(image);
        root.AppendChild(thumb);

        var badge = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        badge.SetValue(FrameworkElement.WidthProperty, 6.0);
        badge.SetValue(FrameworkElement.HeightProperty, 6.0);
        badge.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
        badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        badge.SetValue(DockPanel.DockProperty, Dock.Right);
        badge.SetValue(System.Windows.Shapes.Shape.FillProperty, new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x5B)));
        badge.SetValue(ToolTipService.ToolTipProperty, "已标注");
        badge.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ImageThumbItem.BadgeVisibility)));
        root.AppendChild(badge);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        stack.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        var caption = new FrameworkElementFactory(typeof(TextBlock), "ImageCaption");
        caption.SetValue(TextBlock.FontSizeProperty, 11.0);
        caption.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        caption.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        caption.SetBinding(TextBlock.TextProperty, new Binding(nameof(ImageThumbItem.Caption)));
        caption.SetBinding(ToolTipService.ToolTipProperty, new Binding(nameof(ImageThumbItem.Caption)));
        stack.AppendChild(caption);
        var detail = new FrameworkElementFactory(typeof(TextBlock));
        detail.SetValue(TextBlock.FontSizeProperty, 10.0);
        detail.SetValue(TextBlock.MarginProperty, new Thickness(0, 2, 0, 0));
        detail.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        detail.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x8F)));
        detail.SetBinding(TextBlock.TextProperty, new Binding(nameof(ImageThumbItem.Detail)));
        stack.AppendChild(detail);
        root.AppendChild(stack);

        var template = new DataTemplate { VisualTree = root };
        var annotated = new DataTrigger { Binding = new Binding(nameof(ImageThumbItem.Annotated)), Value = true };
        annotated.Setters.Add(new Setter(TextBlock.ForegroundProperty, ThemeBrush(owner, "SuccessBrush", Color.FromRgb(0x4C, 0xC3, 0x8A)), "ImageCaption"));
        template.Triggers.Add(annotated);
        return template;
    }

    public static Style BuildAnnotationItemStyle(FrameworkElement owner)
    {
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2, 0, 0, 0));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border };
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        var hover = new Trigger { Property = ListBoxItem.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush(owner, "HoverOverlayBrush", Colors.Transparent), "Bd"));
        template.Triggers.Add(hover);
        selected.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush(owner, "AccentSoftBrush", Colors.Transparent), "Bd"));
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush(owner, "AccentBrush", Colors.SteelBlue), "Bd"));
        template.Triggers.Add(selected);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(2, 1, 2, 1)));
        style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        return style;
    }


    public static DataTemplate BuildThumbTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(FrameworkElement.WidthProperty, 104.0);
        grid.SetValue(FrameworkElement.HeightProperty, 64.0);
        grid.SetValue(Panel.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x12, 0x15, 0x18)));
        grid.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ImageThumbItem.Tip)));
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetValue(Image.StretchProperty, Stretch.Uniform);
        image.SetBinding(Image.SourceProperty, new Binding(nameof(ImageThumbItem.Thumbnail)));
        grid.AppendChild(image);
        var placeholder = new FrameworkElementFactory(typeof(TextBlock), "Placeholder");
        placeholder.SetValue(TextBlock.TextProperty, "…");
        placeholder.SetValue(TextBlock.FontSizeProperty, 16.0);
        placeholder.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x78)));
        placeholder.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        placeholder.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        placeholder.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        grid.AppendChild(placeholder);
        var failed = new FrameworkElementFactory(typeof(TextBlock), "Failed");
        failed.SetValue(TextBlock.TextProperty, "×");
        failed.SetValue(TextBlock.FontSizeProperty, 14.0);
        failed.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xE8, 0x6A, 0x5E)));
        failed.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        failed.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        failed.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 0, 0));
        failed.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        grid.AppendChild(failed);
        var template = new DataTemplate { VisualTree = grid };
        var noThumb = new DataTrigger { Binding = new Binding(nameof(ImageThumbItem.HasThumbnail)), Value = false };
        noThumb.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Placeholder"));
        template.Triggers.Add(noThumb);
        var isFailed = new DataTrigger { Binding = new Binding(nameof(ImageThumbItem.Failed)), Value = true };
        isFailed.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Failed"));
        template.Triggers.Add(isFailed);
        return template;
    }

    public static Style BuildThumbItemStyle(FrameworkElement owner)
    {
        var border = new FrameworkElementFactory(typeof(Border), "Bd");
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        border.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(0));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border };
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)), "Bd"));
        template.Triggers.Add(selected);
        var hover = new Trigger { Property = ListBoxItem.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x66, 0x6C, 0x72)), "Bd"));
        template.Triggers.Add(hover);
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(4, 0, 0, 0)));
        style.Setters.Add(new Setter(Control.VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
        return style;
    }

    private static Brush ThemeBrush(FrameworkElement owner, string key, Color fallback)
    {
        var brush = owner.TryFindResource(key) as Brush;
        if (brush is not null) return brush;
        var clone = new SolidColorBrush(fallback);

        clone.Freeze();
        return clone;
    }
}
