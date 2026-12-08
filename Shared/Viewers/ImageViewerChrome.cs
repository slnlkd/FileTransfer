using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 提供 ImageViewer 的标题栏按钮、信息分隔符、悬浮导航箭头及右键菜单构建辅助。
/// </summary>
internal static class ImageViewerChrome
{
    public static ContextMenu BuildContextMenu(
        FrameworkElement owner,
        Func<RemoteEntry> getCurrentEntry,
        Func<bool> canCopy,
        Func<RemoteEntry, Task> copyAsync)
    {
        var menu = new ContextMenu { MinWidth = 220 };
        RemoteEntry? target = null;
        var glyph = new System.Windows.Shapes.Path
        {
            Data = (Geometry)owner.FindResource("IconRestoreGeometry"),
            Style = owner.TryFindResource("IconGlyph") as Style
        };
        glyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "InkBrush");
        var copy = new MenuItem
        {
            Header = "复制",
            Icon = glyph,
            MinHeight = (double)owner.FindResource("ToolbarControlHeight"),
            InputGestureText = "Ctrl+C"
        };
        menu.Items.Add(copy);
        copy.Click += async (_, _) => await copyAsync(target ?? getCurrentEntry());
        menu.Opened += (_, _) =>
        {
            target = getCurrentEntry();
            copy.IsEnabled = canCopy();
        };
        return menu;
    }

    public static Button CreateTitleButton(FrameworkElement owner, string geometryKey, string tooltip, string styleKey = "ViewerCaptionButton")
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)owner.FindResource(geometryKey),
            Style = owner.TryFindResource("IconGlyph") as Style,
            SnapsToDevicePixels = true
        };
        var button = new Button
        {
            Content = icon,
            ToolTip = tooltip,
            Style = owner.TryFindResource(styleKey) as Style
        };
        System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
        return button;
    }

    public static Button CreateIconButton(FrameworkElement owner, string geometryKey, string tooltip, out System.Windows.Shapes.Path icon)
    {
        icon = new System.Windows.Shapes.Path
        {
            Data = (Geometry)owner.FindResource(geometryKey),
            Style = owner.TryFindResource("IconGlyph") as Style,
            SnapsToDevicePixels = true
        };
        var button = new Button
        {
            Content = icon,
            ToolTip = tooltip,
            Foreground = ThemeBrush(owner, "InkBrush", Color.FromRgb(0xE7, 0xE9, 0xEC))
        };
        var style = owner.TryFindResource("IconButton") as Style;
        if (style is not null) button.Style = style;
        return button;
    }

    public static Border CreateInfoSeparator(FrameworkElement owner) => new()
    {
        Width = 1,
        Height = 14,
        Margin = new Thickness(8, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Background = ThemeBrush(owner, "LineBrush", Color.FromRgb(0x36, 0x3C, 0x43))
    };

    public static System.Windows.Shapes.Path CreateInfoIcon(FrameworkElement owner, string geometryKey) => new()
    {
        Data = (Geometry)owner.FindResource(geometryKey),
        Style = owner.TryFindResource("SmallIconGlyph") as Style,
        Stroke = ThemeBrush(owner, "InkBrush", Color.FromRgb(0xE7, 0xE9, 0xEC)),
        Margin = new Thickness(0, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    public static Button CreateArrow(bool right, string caption, HorizontalAlignment alignment, Action<Button, double, int> setArrowVisual)
    {
        // 用同色描边 + 圆角连接，把三角的三个尖角磨圆。
        var triangle = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(right ? "M0,0 L9,7 L0,14 Z" : "M9,0 L0,7 L9,14 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(0xE4, 0xE6, 0xE8)),
            Stroke = new SolidColorBrush(Color.FromRgb(0xE4, 0xE6, 0xE8)),
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 9,
            Height = 14,
            Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true
        };
        var pill = new Border
        {
            Width = 26,
            Height = 68,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x32, 0x36, 0x3A)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
            Child = triangle
        };
        // 指针在箭头上停留约 0.8 秒后才浮出“上一张/下一张”，和 Windows 照片一致放在胶囊正下方。
        var label = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Opacity = 0,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = caption,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xAF, 0xB6)),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(right ? 0 : 8, 0, right ? 8 : 0, 0)
        };
        content.Children.Add(pill);
        content.Children.Add(label);
        // 可见按钮很小，但热区覆盖整条边缘并贯通整个高度，和 Windows 照片一致。
        var button = new Button
        {
            Content = content,
            Width = 124,
            HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Opacity = 0,
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var template = new ControlTemplate(typeof(Button));
        template.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        button.Template = template;
        System.Windows.Automation.AutomationProperties.SetName(button, right ? "下一张图片" : "上一张图片");

        var scale = (ScaleTransform)pill.RenderTransform;
        void Press(bool down)
        {
            var duration = TimeSpan.FromMilliseconds(down ? 70 : 140);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(down ? 0.9 : 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(down ? 0.9 : 1, duration) { EasingFunction = ease });
        }
        static void Fade(UIElement element, double to, int milliseconds)
            => element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        var labelDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        labelDelay.Tick += (_, _) => { labelDelay.Stop(); Fade(label, 1, 120); };
        button.MouseEnter += (_, _) =>
        {
            if (!button.IsEnabled) return;
            setArrowVisual(button, 1, 90);
            labelDelay.Start();
        };
        button.MouseLeave += (_, _) =>
        {
            labelDelay.Stop();
            Fade(label, 0, 100);
            Press(false);
        };
        button.PreviewMouseLeftButtonDown += (_, _) => Press(true);
        button.PreviewMouseLeftButtonUp += (_, _) => Press(false);
        return button;
    }

    private static Brush ThemeBrush(FrameworkElement owner, string key, Color fallback)
    {
        if (owner.TryFindResource(key) is Brush brush) return brush;
        var created = new SolidColorBrush(fallback);
        created.Freeze();
        return created;
    }
}
