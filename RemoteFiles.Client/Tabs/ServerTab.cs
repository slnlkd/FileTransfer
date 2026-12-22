using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RemoteFiles.Desktop;

namespace RemoteFiles.Client;

internal enum ServerTabStatus { Connecting, Online, Disconnected, Failed }

internal sealed class ServerTab
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string Address { get; init; }
    public required ClientSession Session { get; init; }
    public required RemoteBrowser Browser { get; init; }
    public required ServerTabView View { get; init; }
    public ServerTabStatus Status { get; set; } = ServerTabStatus.Disconnected;
    public string ShortName { get; set; } = "";
    public string? Error { get; set; }
    public int Generation { get; set; }
    public AnnotationReportWindow? ReportWindow { get; set; }
    public NgImageExportWindow? ExportWindow { get; set; }
    public string LastStatusText { get; set; } = "就绪";
    public string LastStatusBrush { get; set; } = "MutedBrush";
    public Range? LastStatusHighlight { get; set; }
    public string LastProgressText { get; set; } = "";
    public double LastProgressPercent { get; set; }
    public bool LastProgressIndeterminate { get; set; }
    public bool LastProgressVisible { get; set; }
    public int LastSelected { get; set; }
    public int? LastTotal { get; set; }
    public bool Online => Status == ServerTabStatus.Online;
}

internal sealed class ServerTabView : Border
{
    internal const double FootRadius = 4;
    private readonly Button selectButton = new();
    private readonly Button closeButton = new();
    private readonly TextBlock nameText = new();
    private readonly Ellipse statusDot = new();
    private readonly Border separator = new();
    private readonly ContextMenu menu = new();
    private readonly MenuItem reconnectItem = new() { Header = "重新连接" };
    private readonly MenuItem disconnectItem = new() { Header = "断开" };
    private readonly MenuItem copyItem = new() { Header = "复制地址" };
    private readonly MenuItem closeOthersItem = new() { Header = "关闭其他标签" };
    private bool active, first, hasOtherTabs;
    private ServerTabStatus status = ServerTabStatus.Connecting;
    private string address = "";

    public event EventHandler? SelectRequested;
    public event EventHandler? CloseRequested;
    public event EventHandler? ReconnectRequested;
    public event EventHandler? DisconnectRequested;
    public event EventHandler? CopyAddressRequested;
    public event EventHandler? CloseOthersRequested;

    public ServerTabView(FrameworkElement resources, string address)
    {
        this.address = address;
        Height = 32;
        Margin = new Thickness(0, 11, 0, 0);
        CornerRadius = new CornerRadius(8);
        Background = Brushes.Transparent;

        var icon = new Image
        {
            Source = resources.FindResource("FilesServerImage") as ImageSource,
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        statusDot.Width = statusDot.Height = 6;
        statusDot.Margin = new Thickness(7, 0, 0, 0);
        statusDot.VerticalAlignment = VerticalAlignment.Center;
        statusDot.IsHitTestVisible = false;
        nameText.VerticalAlignment = VerticalAlignment.Center;
        nameText.Margin = new Thickness(6, 0, 4, 0);
        nameText.SetResourceReference(TextBlock.FontSizeProperty, "FilesBodySize");
        nameText.TextTrimming = TextTrimming.CharacterEllipsis;
        nameText.IsHitTestVisible = false;

        selectButton.Background = Brushes.Transparent;
        selectButton.BorderThickness = new Thickness(0);
        selectButton.Padding = new Thickness(0);
        selectButton.Margin = new Thickness(-10, 0, 0, 0);
        selectButton.Focusable = true;
        selectButton.IsTabStop = true;
        selectButton.FocusVisualStyle = (Style)resources.FindResource("FilesFocus");
        selectButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        selectButton.VerticalAlignment = VerticalAlignment.Stretch;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(selectButton, true);
        selectButton.Template = TransparentButtonTemplate();
        selectButton.Click += (_, _) => SelectRequested?.Invoke(this, EventArgs.Empty);

        var closeGlyph = new Path
        {
            Data = Geometry.Parse("M3,3 L11,11 M11,3 L3,11"),
            Width = 9,
            Height = 9,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.15,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        closeGlyph.SetResourceReference(Shape.StrokeProperty, "MutedBrush");
        closeButton.Content = closeGlyph;
        closeButton.Style = resources.FindResource("ServerTabCloseButton") as Style;
        closeButton.ToolTip = "关闭标签";
        closeButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        var root = new Grid { Margin = new Thickness(10, 0, 0, 0) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(icon, 0);
        Grid.SetColumn(statusDot, 1);
        Grid.SetColumn(nameText, 2);
        Grid.SetColumnSpan(selectButton, 3);
        Grid.SetColumn(closeButton, 3);
        root.Children.Add(icon);
        root.Children.Add(statusDot);
        root.Children.Add(nameText);
        root.Children.Add(selectButton);
        root.Children.Add(closeButton);

        separator.Width = 1;
        separator.Height = 16;
        separator.HorizontalAlignment = HorizontalAlignment.Left;
        separator.VerticalAlignment = VerticalAlignment.Center;
        separator.IsHitTestVisible = false;
        separator.SetResourceReference(BackgroundProperty, "LineBrush");

        var surface = new Grid();
        surface.Children.Add(root);
        surface.Children.Add(separator);
        Child = surface;

        menu.Items.Add(reconnectItem);
        menu.Items.Add(disconnectItem);
        menu.Items.Add(copyItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(closeOthersItem);
        reconnectItem.Click += (_, _) => ReconnectRequested?.Invoke(this, EventArgs.Empty);
        disconnectItem.Click += (_, _) => DisconnectRequested?.Invoke(this, EventArgs.Empty);
        copyItem.Click += (_, _) => CopyAddressRequested?.Invoke(this, EventArgs.Empty);
        closeOthersItem.Click += (_, _) => CloseOthersRequested?.Invoke(this, EventArgs.Empty);
        menu.Opened += (_, _) => UpdateMenuState();
        ContextMenu = menu;

        MouseEnter += (_, _) => ApplyBackground();
        MouseLeave += (_, _) => ApplyBackground();
        ApplyBackground();
    }

    private static ControlTemplate TransparentButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(BackgroundProperty, Brushes.Transparent);
        template.VisualTree = border;
        return template;
    }

    public void Update(string shortName, string address, ServerTabStatus status, bool active, bool showSeparator, bool hasOtherTabs)
    {
        this.address = address;
        if (this.active != active)
        {
            this.active = active;
            Panel.SetZIndex(this, active ? 1 : 0);
            InvalidateVisual();
        }
        this.first = showSeparator;
        this.status = status;
        this.hasOtherTabs = hasOtherTabs;
        nameText.Text = shortName;
        nameText.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        var statusText = status switch
        {
            ServerTabStatus.Online => "已连接",
            ServerTabStatus.Connecting => "连接中…",
            ServerTabStatus.Failed => "连接失败",
            _ => "已断开"
        };
        statusDot.SetResourceReference(Shape.FillProperty, status switch
        {
            ServerTabStatus.Online => "SuccessBrush",
            ServerTabStatus.Connecting => "AnnotationActionBrush",
            ServerTabStatus.Failed => "DangerBrush",
            _ => "MutedBrush"
        });
        var description = $"服务器 {address}，{statusText}";
        AutomationProperties.SetName(selectButton, description);
        ToolTip = description;
        closeButton.ToolTip = "关闭 " + shortName;
        AutomationProperties.SetName(closeButton, "关闭服务器 " + address);
        separator.Visibility = showSeparator ? Visibility.Visible : Visibility.Collapsed;
        ApplyBackground();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!active)
        {
            base.OnRender(dc);
            return;
        }

        // Files 活动标签上角内收，下角反向延伸到导航栏。整块填充避免分数 DPI 下拼接出细缝。
        double w = RenderSize.Width, h = RenderSize.Height;
        const double r = FootRadius, top = 8;
        var outline = new StreamGeometry();
        using (var path = outline.Open())
        {
            path.BeginFigure(new Point(-r, h), true, true);
            path.ArcTo(new Point(0, h - r), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
            path.LineTo(new Point(0, top), true, false);
            path.ArcTo(new Point(top, 0), new Size(top, top), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(w - top, 0), true, false);
            path.ArcTo(new Point(w, top), new Size(top, top), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(w, h - r), true, false);
            path.ArcTo(new Point(w + r, h), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        outline.Freeze();
        dc.DrawGeometry(Background, null, outline);
    }

    private void ApplyBackground()
    {
        nameText.SetResourceReference(TextBlock.ForegroundProperty, active || IsMouseOver ? "InkBrush" : "MutedBrush");
        if (active) SetResourceReference(BackgroundProperty, "CanvasBrush");
        else if (IsMouseOver) SetResourceReference(BackgroundProperty, "TabHoverBrush");
        else Background = Brushes.Transparent;
    }

    private void UpdateMenuState()
    {
        reconnectItem.IsEnabled = status != ServerTabStatus.Connecting;
        disconnectItem.IsEnabled = status == ServerTabStatus.Online;
        closeOthersItem.IsEnabled = hasOtherTabs;
    }
}
