using System.IO;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 图片查看器：参考 Windows 照片的深色界面。
/// 默认只显示图片；缩略图条按需展开；右下角提供缩放、实际大小和全屏。
/// </summary>
public sealed class ImageViewer : Window
{
    private readonly RemoteFileClient client;
    private readonly CancellationToken connectionToken;
    private readonly string serverLabel;
    private RemoteEntry[] images;
    private readonly Image image = new() { Stretch = Stretch.Fill, RenderTransformOrigin = new Point(0, 0) };
    private readonly ScaleTransform scale = new(1, 1);
    private readonly TranslateTransform translate = new();
    private readonly Canvas canvas = new() { ClipToBounds = true };
    private readonly Grid stage = new();
    // 指针离开图片区域后延迟 0.9 秒再收起两侧箭头，避免贴着边缘操作时闪烁。
    private readonly DispatcherTimer arrowHideTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private const double ArrowDimOpacity = 0.42;
    private readonly TextBlock stageMessage = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 12,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 420,
        Margin = new Thickness(24),
        Visibility = Visibility.Collapsed,
        IsHitTestVisible = false
    };
    private readonly TextBlock formatText = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11
    };
    private readonly TextBlock dimensionText = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11,
        Margin = new Thickness(0, 0, 0, 0)
    };
    private readonly TextBlock sizeText = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 11
    };
    private readonly StackPanel infoPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock pixelPosition = new()
    {
        FontSize = 11, Width = 104, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly System.Windows.Documents.Run pixelNumbers = new("—, —");
    private readonly TextBlock titleText = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private TextBlock? annotationPathLabel;
    private AnnotationContext? annotation;
    private ListBox? annotationList;
    private AnnotationPanel? annotationPanel;
    private Grid? annotationColumns, annotationWorkspace;
    private readonly StackPanel titleButtons;
    private readonly Grid statusGrid;
    private TextBlock? continuousMessage;
    private ProgressBar? continuousLoadingIndicator;
    private DayAnnotationSession? continuousSession;
    private ContinuousAnnotationBar? continuousBar;
    private Func<AnnotationBatchWrite, Task>? writeContinuous;
    private Func<Task>? retryContinuousAction;
    private string? continuousOperator;
    private bool batchTransitioning, continuousImageLoading;
    private string continuousError = "";
    private bool ContinuousBlocked => continuousSession is { } session && (batchTransitioning || continuousImageLoading
        || continuousError.Length > 0 || session.IsLoading || session.IsFinished || session.IsStopped
        || session.Error.Length > 0 || session.CurrentBatch?.Path != annotation?.FolderPath);
    private bool annotationDirty => annotationPanel?.Model.IsDirty == true;
    private bool annotationWriting => annotationPanel?.Model.IsWriting == true;
    public bool IsAnnotationWriting => annotationWriting;
    public bool HasUnsavedAnnotation => annotationDirty;
    public AnnotationViewModel? AnnotationModel => annotationPanel?.Model;
    private bool imageActionBusy;
    private bool onlyAnnotated { get => navigation.OnlyAnnotated; set => navigation.OnlyAnnotated = value; }
    private readonly Button previousArrow;
    private readonly Button nextArrow;
    private readonly Border titleBar;
    private readonly Border thumbBar;
    private readonly Button thumbToggle;
    private readonly Button fullscreenButton;
    private readonly Button actualSizeButton;
    private readonly System.Windows.Shapes.Path actualSizeIcon;
    private readonly TextBox percentBox = new();
    private readonly Slider zoomSlider = new();
    private readonly System.Windows.Shapes.Path fullscreenIcon;
    private readonly CancellationTokenSource lifetime = new();
    private ImageReadCache imageReads;
    private ImageLoadingService imageLoader;
    private readonly ObservableCollection<ImageThumbItem> thumbs = [];
    private readonly ListBox thumbList = new();
    private ImageThumbnailService thumbService;
    private readonly System.Windows.Threading.DispatcherTimer thumbScrollTimer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    private ScrollViewer? thumbScrollViewer;
    private double thumbScrollFrom, thumbScrollTo;
    private int thumbScrollElapsed;
    private const int ThumbScrollDuration = 220;
    private bool syncingThumb;
    private bool syncingAnnotation;
    private CancellationTokenSource? loadCancel;
    private int loadVersion;
    private ImageNavigationState navigation;
    private int index => navigation.CurrentIndex;
    private readonly ImageZoomState zoomState = new();
    private double zoom { get => zoomState.Zoom; set => zoomState.SetZoom(value, zoomState.FitMode); }
    private bool fitMode { get => zoomState.FitMode; set => zoomState.FitMode = value; }
    private bool dragging;
    private bool fullscreen;
    private bool updatingZoom;
    private Point dragStart;
    private double dragOriginX, dragOriginY;
    public string CurrentPath => images[index].Path;
    public bool AnnotationSubmitted => AnnotationOutcome == AnnotationWriteKind.Submit;
    public AnnotationWriteKind? AnnotationOutcome { get; private set; }
    public RemoteAnnotation? SavedAnnotation { get; private set; }

    public ImageViewer(RemoteFileClient client, RemoteEntry[] images, string selected, AnnotationContext? annotation = null,
        CancellationToken connectionToken = default)
    {
        UseDarkTheme();
        ThemeLoader.ApplyClientPalette(this);
        this.client = client;
        this.connectionToken = connectionToken;
        serverLabel = RemoteEndpointLabel.Format(client.Host, client.Port);
        imageReads = new(client.ReadImageAsync);
        imageLoader = new(imageReads.ReadAsync);
        thumbService = new(imageReads.ReadAsync);
        this.annotation = annotation;
        // 标注模式保持传入顺序（与文件列表一致）；普通查看按创建时间排序。
        this.images = annotation is null
            ? images.OrderBy(e => e.CreatedUtc).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray()
            : images.ToArray();
        int initialIndex = Array.FindIndex(this.images, e => e.Path == selected);
        if (initialIndex < 0) throw new IOException("图片已从目录移除，请刷新后重试");
        navigation = new ImageNavigationState(this.images, initialIndex);
        for (int i = 0; i < this.images.Length; i++)
        {
            var thumb = new ImageThumbItem(i, this.images[i], i + 1);
            if (annotation is not null) thumb.Annotated = annotation.GetImageHistory(this.images[i].Name).Count > 0;
            thumbs.Add(thumb);
        }
        onlyAnnotated = annotation is { HistoryReadError: null } && thumbs[initialIndex].Annotated;

        Width = 1180; Height = 820; MinWidth = 720; MinHeight = 480;
        Title = annotation is null ? $"图片查看 · {serverLabel}" : $"{annotation.DisplayPath} · {serverLabel}";
        Background = ThemeBrush("CanvasBrush", Color.FromRgb(0x17, 0x1A, 0x1D));
        Foreground = ThemeBrush("InkBrush", Color.FromRgb(0xE7, 0xE9, 0xEC));
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 12;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // 支持独立最小化的窗口需要任务栏入口，否则 Windows 会把它缩成桌面角落的横条。
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 36,
            ResizeBorderThickness = new Thickness(6),
            UseAeroCaptionButtons = false
        });

        var line = ThemeBrush("LineBrush", Color.FromRgb(0x36, 0x3C, 0x43));
        var header = ThemeBrush("HeaderBrush", Color.FromRgb(0x20, 0x24, 0x29));
        var surface = ThemeBrush("SurfaceBrush", Color.FromRgb(0x24, 0x28, 0x2D));
        var muted = ThemeBrush("MutedBrush", Color.FromRgb(0xA9, 0xAF, 0xB6));
        var danger = ThemeBrush("DangerBrush", Color.FromRgb(0xF0, 0x8A, 0x80));
        var stageText = new SolidColorBrush(Color.FromRgb(0xAE, 0xB8, 0xC2));

        var infoBrush = ThemeBrush("InkBrush", Color.FromRgb(0xE7, 0xE9, 0xEC));
        formatText.Foreground = infoBrush;
        dimensionText.Foreground = infoBrush;
        sizeText.Foreground = infoBrush;
        titleText.Foreground = Foreground;
        stageMessage.Foreground = stageText;
        previousArrow = ImageViewerChrome.CreateArrow(false, "上一张", HorizontalAlignment.Left, SetArrowVisual);
        nextArrow = ImageViewerChrome.CreateArrow(true, "下一张", HorizontalAlignment.Right, SetArrowVisual);

        var panel = new DockPanel();

        // 等宽的左右区域让文件名始终以整个窗口为中心。
        titleButtons = new StackPanel { Orientation = Orientation.Horizontal };
        var minimize = ImageViewerChrome.CreateTitleButton(this, "IconMinimizeGeometry", "最小化");
        var maximize = ImageViewerChrome.CreateTitleButton(this, "IconMaximizeGeometry", "最大化 / 还原");
        var close = ImageViewerChrome.CreateTitleButton(this, "IconCloseGeometry", "关闭", "ViewerCloseButton");
        foreach (var button in new[] { minimize, maximize, close })
        {
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            titleButtons.Children.Add(button);
        }
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        maximize.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        close.Click += (_, _) => Close();
        StateChanged += (_, _) =>
        {
            if (maximize.Content is System.Windows.Shapes.Path icon)
                icon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "IconRestoreGeometry" : "IconMaximizeGeometry");
        };
        var titleGrid = new Grid { Height = 36 };
        double captionWidth = titleButtons.Children.Count * close.Width;
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = captionWidth });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = captionWidth });
        titleText.Margin = new Thickness(8, 0, 8, 0);
        titleText.TextAlignment = TextAlignment.Center;
        Grid.SetColumn(titleText, 1);
        titleGrid.Children.Add(titleText);
        var serverText = new TextBlock
        {
            Text = serverLabel,
            Foreground = muted,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = "来源服务器 " + serverLabel
        };
        if (annotation is not null)
        {
            var pathLabel = annotationPathLabel = new TextBlock
            {
                Text = annotation.DisplayPath,
                Foreground = muted,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var titleLeft = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(serverText, Dock.Left);
            titleLeft.Children.Add(serverText);
            titleLeft.Children.Add(pathLabel);
            titleGrid.Children.Add(titleLeft);
        }
        else titleGrid.Children.Add(serverText);
        titleButtons.HorizontalAlignment = HorizontalAlignment.Right;
        titleButtons.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titleButtons, 2);
        titleGrid.Children.Add(titleButtons);
        titleBar = new Border
        {
            Background = Background,
            Child = titleGrid
        };
        DockPanel.SetDock(titleBar, Dock.Top);
        panel.Children.Add(titleBar);

        // 图片舞台：Canvas + 缩放/平移变换，鼠标滚轮缩放、放大后可拖动。
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var transform = new TransformGroup();
        transform.Children.Add(scale);
        transform.Children.Add(translate);
        image.RenderTransform = transform;
        canvas.Children.Add(image);
        stage.Background = Brushes.Transparent;
        stage.FocusVisualStyle = null;
        stage.ClipToBounds = true;
        stage.Children.Add(canvas);
        stage.Children.Add(stageMessage);
        stage.Children.Add(previousArrow);
        stage.Children.Add(nextArrow);
        stage.ContextMenu = ImageViewerChrome.BuildContextMenu(this, () => this.images[index],
            () => image.Source is not null && !imageActionBusy && !ContinuousBlocked, CopyImageAsync);
        stage.PreviewMouseRightButtonDown += (_, _) => { if (annotation is not null) stage.Focus(); };
        canvas.SizeChanged += (_, _) => { if (fitMode) FitToWindow(); else UpdateCursor(); };
        stage.MouseMove += Stage_MouseMove;
        stage.MouseEnter += Stage_MouseEnter;
        stage.MouseLeave += Stage_MouseLeave;
        arrowHideTimer.Tick += (_, _) =>
        {
            arrowHideTimer.Stop();
            SetArrowVisual(previousArrow, 0, 180);
            SetArrowVisual(nextArrow, 0, 180);
        };
        canvas.PreviewMouseWheel += Canvas_MouseWheel;
        canvas.MouseLeftButtonDown += Canvas_MouseLeftButtonDown;
        canvas.MouseMove += Canvas_MouseMove;
        canvas.MouseLeftButtonUp += Canvas_MouseLeftButtonUp;
        canvas.MouseLeave += (_, _) => { if (dragging) EndDrag(); };

        // 底部缩略图条：默认隐藏，点击状态栏左侧的胶片按钮后展开。
        thumbList.ItemsSource = thumbs;
        thumbList.Background = Brushes.Transparent;
        thumbList.BorderThickness = new Thickness(0);
        thumbList.Padding = new Thickness(4, 4, 4, 0);
        thumbList.SelectionChanged += Thumb_SelectionChanged;
        thumbList.PreviewMouseWheel += Thumb_MouseWheel;
        thumbList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Thumb_ScrollChanged));
        thumbList.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (thumbList.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
                Dispatcher.BeginInvoke(new Action(LoadRealizedThumbs), System.Windows.Threading.DispatcherPriority.Background);
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(thumbList, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(thumbList, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(thumbList, true);
        VirtualizingPanel.SetVirtualizationMode(thumbList, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(thumbList, ScrollUnit.Pixel);
        var thumbPanel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        thumbPanel.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
        thumbList.ItemsPanel = new ItemsPanelTemplate(thumbPanel);
        thumbList.ItemTemplate = ImageViewerTemplates.BuildThumbTemplate();
        thumbList.ItemContainerStyle = ImageViewerTemplates.BuildThumbItemStyle(this);
        if (ThemeStyle("ThumbnailScrollBarStyle") is { } thumbScrollStyle)
            thumbList.Resources.Add(typeof(ScrollBar), thumbScrollStyle);
        thumbList.PreviewMouseDown += (_, _) => thumbScrollTimer.Stop();
        thumbScrollTimer.Tick += (_, _) => TickThumbScroll();
        thumbBar = new Border
        {
            Height = 108,
            Background = header,
            BorderBrush = line,
            BorderThickness = new Thickness(0),
            Child = thumbList,
            Visibility = Visibility.Collapsed
        };
        DockPanel.SetDock(thumbBar, Dock.Bottom);

        // 状态栏：左侧缩略图开关 + 图片信息；右侧缩放控件。
        thumbToggle = ImageViewerChrome.CreateIconButton(this, "IconFilmstripGeometry", "显示缩略图", out _);
        thumbToggle.Width = 30;
        thumbToggle.Height = 30;
        thumbToggle.Click += (_, _) => ToggleThumbnails();
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(thumbToggle);
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoSeparator(this));
        infoPanel.Children.Add(formatText);
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoSeparator(this));
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoIcon(this, "IconDimensionsGeometry"));
        infoPanel.Children.Add(dimensionText);
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoSeparator(this));
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoIcon(this, "IconSizeGeometry"));
        infoPanel.Children.Add(sizeText);
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoSeparator(this));
        pixelPosition.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        pixelNumbers.SetResourceReference(System.Windows.Documents.Run.ForegroundProperty, "AccentBrush");
        pixelPosition.Inlines.Add(pixelNumbers);
        pixelPosition.Inlines.Add(new System.Windows.Documents.Run(" 像素"));
        pixelPosition.ToolTip = "鼠标所在的原图像素坐标";
        infoPanel.Children.Add(pixelPosition);
        left.Children.Add(infoPanel);

        actualSizeButton = ImageViewerChrome.CreateIconButton(this, "IconActualSizeGeometry", "缩放到实际大小 (100%)", out var actualSizeGlyph);
        actualSizeIcon = actualSizeGlyph;
        actualSizeButton.Click += (_, _) => ToggleActualSize();

        percentBox.Width = 52; percentBox.Height = 24; percentBox.MinHeight = 22; percentBox.FontSize = 11;
        percentBox.TextAlignment = TextAlignment.Center;
        percentBox.VerticalContentAlignment = VerticalAlignment.Center;
        percentBox.Padding = new Thickness(0);
        percentBox.ToolTip = "输入百分比后按回车，或点右侧箭头选择预设";
        percentBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ApplyPercentText(); } };
        percentBox.LostFocus += (_, _) => UpdateZoomUi();
        percentBox.GotKeyboardFocus += (_, _) => percentBox.SelectAll();
        var percentArrow = ImageViewerChrome.CreateIconButton(this, "IconChevronGeometry", "选择缩放比例", out _);
        percentArrow.Width = 22;
        percentArrow.Click += (_, _) => ShowZoomPresets(percentArrow);
        var percentPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        percentPanel.Children.Add(percentBox);
        percentPanel.Children.Add(percentArrow);

        var zoomOut = ImageViewerChrome.CreateIconButton(this, "IconZoomOutGeometry", "缩小 (Ctrl+-)", out _);
        zoomOut.Click += (_, _) => ZoomAtCenter(zoom / 1.15);
        var zoomIn = ImageViewerChrome.CreateIconButton(this, "IconZoomInGeometry", "放大 (Ctrl++)", out _);
        zoomIn.Click += (_, _) => ZoomAtCenter(zoom * 1.15);
        zoomSlider.Width = 110;
        zoomSlider.Height = 20;
        zoomSlider.Minimum = 10;
        zoomSlider.Maximum = 800;
        zoomSlider.IsMoveToPointEnabled = true;
        zoomSlider.VerticalAlignment = VerticalAlignment.Center;
        zoomSlider.ToolTip = "拖动调整缩放";
        zoomSlider.ValueChanged += (_, e) => { if (!updatingZoom) ZoomAtCenter(e.NewValue / 100d, animate: false); };
        fullscreenButton = ImageViewerChrome.CreateIconButton(this, "IconExpandGeometry", "全屏 (F11)", out var fullscreenGlyph);
        fullscreenIcon = fullscreenGlyph;
        fullscreenButton.Click += (_, _) => ToggleFullscreen();

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var element in new FrameworkElement[] { actualSizeButton, percentPanel, zoomOut, zoomSlider, zoomIn, fullscreenButton })
        {
            element.Margin = new Thickness(4, 0, 0, 0);
            right.Children.Add(element);
        }

        statusGrid = new Grid();
        statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        statusGrid.Children.Add(left);
        Grid.SetColumn(right, 1);
        statusGrid.Children.Add(right);
        var statusBar = new Border
        {
            Height = 40,
            Padding = new Thickness(16, 0, 12, 0),
            Background = Background,
            Child = statusGrid
        };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        panel.Children.Add(statusBar);
        var previewFrame = new Border
        {
            Child = stage,
            BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)FindResource("PanelCornerRadius"),
            SnapsToDevicePixels = true
        };
        previewFrame.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        var stageClip = new RectangleGeometry
        {
            RadiusX = previewFrame.CornerRadius.TopLeft - previewFrame.BorderThickness.Left,
            RadiusY = previewFrame.CornerRadius.TopLeft - previewFrame.BorderThickness.Top
        };
        stage.Clip = stageClip;
        stage.SizeChanged += (_, e) => stageClip.Rect = new Rect(e.NewSize);
        // 先停靠状态栏，再停靠缩略图条，最后让舞台填充剩余空间。
        panel.Children.Add(thumbBar);
        panel.Children.Add(previewFrame);

        if (annotation is null) Content = panel;
        else
        {
            // 标注模式：标题栏提到最上面，下面分「图片列表 / 大图 / 标注」三栏。
            panel.Children.Remove(titleBar);
            panel.Children.Remove(statusBar);
            var shell = new DockPanel();
            shell.Children.Add(titleBar);
            shell.Children.Add(statusBar);
            var columns = annotationColumns = new Grid { Margin = new Thickness(12, 4, 12, 0) };
            var listColumn = new ColumnDefinition { Width = new GridLength(244) };
            columns.ColumnDefinitions.Add(listColumn);
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320), MinWidth = 260, MaxWidth = 420 });
            var panelLine = ThemeBrush("HairlineBrush", Color.FromRgb(0x2C, 0x31, 0x37));
            panel.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(panel, 1);
            columns.Children.Add(panel);
            var splitter = new GridSplitter
            {
                Foreground = Brushes.Transparent,
                FocusVisualStyle = null,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                ToolTip = "调整标注面板宽度"
            };
            System.Windows.Automation.AutomationProperties.SetName(splitter, "调整标注面板宽度");
            Grid.SetColumn(splitter, 2);
            columns.Children.Add(splitter);
            BuildAnnotationBatchViews(columns);
            annotationWorkspace = new Grid();
            continuousMessage = new TextBlock { FontSize = 15, TextWrapping = TextWrapping.Wrap, MaxWidth = 520,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center, Margin = new Thickness(24), Visibility = Visibility.Collapsed };
            continuousMessage.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            annotationWorkspace.Children.Add(columns);
            annotationWorkspace.Children.Add(continuousMessage);
            continuousLoadingIndicator = new ProgressBar { Width = 100, Height = 3, IsIndeterminate = true,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed };
            continuousLoadingIndicator.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            annotationWorkspace.Children.Add(continuousLoadingIndicator);
            shell.Children.Add(annotationWorkspace);
            Content = shell;
            // 标注模式下左栏已经承担了切换图片的职责，底部胶片条和它的分隔线一起隐藏。
            thumbToggle.Visibility = Visibility.Collapsed;
            thumbBar.Visibility = Visibility.Collapsed;
            if (infoPanel.Children.Count > 0 && infoPanel.Children[0] is Border) infoPanel.Children.RemoveAt(0);
            // 按屏幕可用区域自适应，不强行放大到 1440×900（高 DPI 下会超出屏幕）。
            var workArea = SystemParameters.WorkArea;
            MinWidth = 880;
            MinHeight = 480;
            Width = Math.Clamp(workArea.Width * 0.9, MinWidth, 1440);
            Height = Math.Clamp(workArea.Height * 0.9, MinHeight, 900);
            stage.Focusable = true;
            System.Windows.Automation.AutomationProperties.SetName(stage, "图片预览");
            stage.PreviewMouseLeftButtonDown += (_, _) => stage.Focus();
            FocusManager.SetFocusedElement(this, stage);
            bool initialFocusApplied = false;
            void FocusPreviewOnOpen()
            {
                if (initialFocusApplied || !IsLoaded || !IsActive) return;
                initialFocusApplied = stage.IsKeyboardFocusWithin || stage.Focus();
            }
            Activated += (_, _) => FocusPreviewOnOpen();
            Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(FocusPreviewOnOpen), DispatcherPriority.Input);
        }

        Loaded += async (_, _) =>
        {
            FitToWindow();
            if (!lifetime.IsCancellationRequested)
                await Task.WhenAll(ShowCurrentAsync(), LoadAnnotationDictionaryAsync());
            batchTransitioning = false;
            RefreshContinuousChrome();
        };
        previousArrow.Click += async (_, _) => await MoveAsync(-1);
        nextArrow.Click += async (_, _) => await MoveAsync(1);
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right) || e.OriginalSource is TextBoxBase) return;
            e.Handled = true;
            await MoveAsync(e.Key == Key.Left ? -1 : 1);
        };
        PreviewKeyDown += async (_, e) =>
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.C && Keyboard.FocusedElement is not TextBox
                && (annotation is null || stage.IsKeyboardFocusWithin || annotationList?.IsKeyboardFocusWithin == true))
            {
                e.Handled = true;
                await CopyImageAsync(this.images[index]);
            }
            else if (e.Key == Key.Escape && fullscreen) { e.Handled = true; ToggleFullscreen(); }
            else if (e.Key == Key.F11) { e.Handled = true; ToggleFullscreen(); }
            else if (ctrl && e.Key is Key.OemPlus or Key.Add) { e.Handled = true; ZoomAtCenter(zoom * 1.15); }
            else if (ctrl && e.Key is Key.OemMinus or Key.Subtract) { e.Handled = true; ZoomAtCenter(zoom / 1.15); }
        };
        Closing += (_, e) => { e.Cancel = annotationWriting || !ConfirmDiscard("关闭窗口"); };
        Closed += (_, _) =>
        {
            if (continuousSession is { } session) { session.PropertyChanged -= ContinuousSessionChanged; session.Dispose(); }
            lifetime.Cancel();
            thumbScrollTimer.Stop();
            annotationPanel?.Dispose();
            ReleaseImages();
        };
        UpdateZoomUi();
    }

    private void ReleaseImages()
    {
        loadCancel?.Cancel();
        imageLoader.Dispose();
        thumbService.Dispose();
        imageReads.Dispose();
        image.Source = null;
    }

    public void EnableContinuousAnnotation(DayAnnotationSession session, Func<Task> advance, Func<AnnotationBatchWrite, Task> written)
    {
        if (annotationColumns is null) throw new InvalidOperationException("需要标注窗口");
        continuousSession = session; writeContinuous = written;
        batchTransitioning = true;
        continuousBar = new ContinuousAnnotationBar(this);
        continuousBar.SkipRequested += async () =>
        {
            if (annotationWriting || ContinuousBlocked || !ConfirmDiscard("跳过本批")) return;
            if (session.CurrentPending && !session.SkipCurrent()) return;
            await RunContinuousActionAsync(advance);
        };
        continuousBar.RetryRequested += async () =>
        {
            if (retryContinuousAction is { } retry) await RunContinuousActionAsync(retry);
            else if (continuousError.Length > 0 && session.CurrentData is { } data) await SwitchAnnotationBatchAsync(data);
            else await RunContinuousActionAsync(advance);
        };
        continuousBar.EndRequested += Close;
        // 两种模式共用标题、表单和 40 DIP 状态栏，不再添加额外顶栏。
        titleButtons.Children.Insert(0, continuousBar.ActionsView);
        if (titleBar.Child is Grid titleGrid)
        {
            // 右侧按工具实际宽度布局；剩余空间分给目录和文件名，避免小窗口中互相遮挡。
            titleGrid.ColumnDefinitions[0].MinWidth = 0;
            titleGrid.ColumnDefinitions[2].Width = GridLength.Auto;
        }
        var zoomControls = statusGrid.Children.Cast<UIElement>().Single(child => Grid.GetColumn(child) == 1);
        statusGrid.ColumnDefinitions[0].Width = GridLength.Auto;
        statusGrid.ColumnDefinitions.Insert(1, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(zoomControls, 2);
        Grid.SetColumn(continuousBar.StatusView, 1);
        statusGrid.Children.Add(continuousBar.StatusView);
        pixelPosition.Width = double.NaN;
        infoPanel.Children.Add(ImageViewerChrome.CreateInfoSeparator(this));
        session.PropertyChanged += ContinuousSessionChanged;
        RefreshContinuousChrome();
    }

    private void ContinuousSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (continuousSession?.IsStopped == true)
        {
            loadCancel?.Cancel();
            annotationPanel?.Dispose();
            ReleaseImages();
        }
        RefreshContinuousChrome();
    }

    private void RefreshContinuousChrome()
    {
        if (lifetime.IsCancellationRequested || continuousSession is not { } session
            || continuousBar is null || annotationColumns is null || continuousMessage is null) return;
        continuousBar.Render(session, batchTransitioning || continuousImageLoading, annotationWriting, continuousError.Length > 0);
        bool blocked = ContinuousBlocked;
        annotationColumns.IsEnabled = !blocked;
        annotationColumns.Visibility = blocked ? Visibility.Hidden : Visibility.Visible;
        continuousMessage.Text = session.IsStopped || session.IsFinished ? session.Message
            : continuousError.Length > 0 ? continuousError
            : session.Error.Length > 0 ? session.Message + "\n" + session.Error : "";
        continuousMessage.Visibility = blocked && continuousMessage.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (continuousLoadingIndicator is not null)
            continuousLoadingIndicator.Visibility = blocked && continuousMessage.Text.Length == 0
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RunContinuousActionAsync(Func<Task> action)
    {
        try { continuousError = ""; retryContinuousAction = null; await action(); }
        catch (Exception ex) when (!lifetime.IsCancellationRequested)
        {
            retryContinuousAction = action;
            continuousError = "标注内容加载失败（已提交内容不受影响）：" + ex.Message;
            batchTransitioning = false;
        }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally { if (!lifetime.IsCancellationRequested) RefreshContinuousChrome(); }
    }

    public async Task SwitchAnnotationBatchAsync(AnnotationBatchData data)
    {
        if (lifetime.IsCancellationRequested || continuousSession?.IsStopped == true) return;
        if (annotationColumns is null || data.Images.Length == 0) throw new IOException("批次没有可标注图片");
        batchTransitioning = true; continuousError = "";
        RefreshContinuousChrome();
        try
        {
            ++loadVersion; loadCancel?.Cancel();
            if (annotationPanel is { Model.IsEditing: false }) continuousOperator = annotationPanel.Model.Operator;
            annotationPanel?.Dispose();
            ReleaseImages();
            imageReads = new(client.ReadImageAsync);
            imageLoader = new(imageReads.ReadAsync);
            thumbService = new(imageReads.ReadAsync);
            annotationList = null;
            foreach (var child in annotationColumns.Children.OfType<UIElement>().Where(child => Grid.GetColumn(child) is 0 or 3).ToArray())
                annotationColumns.Children.Remove(child);
            annotation = data.Context;
            if (annotationPathLabel is not null)
            {
                annotationPathLabel.Text = annotation.DisplayPath;
            }
            images = data.Images.ToArray(); navigation = new(images);
            thumbs.Clear();
            for (int i = 0; i < images.Length; i++)
                thumbs.Add(new ImageThumbItem(i, images[i], i + 1) { Annotated = annotation.GetImageHistory(images[i].Name).Count > 0 });
            image.Source = null;
            BuildAnnotationBatchViews(annotationColumns);
            await Task.WhenAll(ShowCurrentAsync(), LoadAnnotationDictionaryAsync());
            if (image.Source is null && !lifetime.IsCancellationRequested) continuousError = "当前批次图片加载失败，请点击重试";
        }
        catch (Exception ex) when (!lifetime.IsCancellationRequested) { continuousError = "切换批次失败：" + ex.Message; }
        catch (Exception) when (lifetime.IsCancellationRequested) { }
        finally
        {
            batchTransitioning = false;
            RefreshContinuousChrome();
            if (!ContinuousBlocked) { continuousBar?.Pulse(); stage.Focus(); }
        }
    }

    private async void AnnotationWritten(AnnotationWriteKind kind)
    {
        if (lifetime.IsCancellationRequested || annotation is null || annotationPanel is null) return;
        AnnotationOutcome = kind; SavedAnnotation = annotationPanel.Model.SavedAnnotation;
        if (continuousSession is not null && writeContinuous is not null)
        {
            batchTransitioning = true;
            RefreshContinuousChrome();
            var write = new AnnotationBatchWrite(annotation.FolderPath, images[index].Name, kind, SavedAnnotation);
            await RunContinuousActionAsync(() => writeContinuous(write));
            batchTransitioning = false;
            RefreshContinuousChrome();
            return;
        }
        var owner = Owner;
        Close();
        Toast.Show(owner, kind switch { AnnotationWriteKind.Edit => "标注已修改", AnnotationWriteKind.Revoke => "该图片的标注已撤销", _ => "标注已提交" }, ToastKind.Success);
    }

    private void BuildAnnotationBatchViews(Grid columns)
    {
        var context = annotation ?? throw new InvalidOperationException("需要标注上下文");
        var sidebar = new ImageAnnotationSidebar(this, thumbs, ThemeBrush("SurfaceBrush", Color.FromRgb(0x24, 0x28, 0x2D)), ThemeBrush("HairlineBrush", Color.FromRgb(0x2C, 0x31, 0x37)), ThemeBrush("MutedBrush", Color.FromRgb(0x9B, 0xA1, 0xA6)), columns.ColumnDefinitions[0]);
        if (onlyAnnotated) sidebar.ApplyFilter(true);
        var list = annotationList = sidebar.List;
        list.SelectionChanged += async (_, _) =>
        {
            if (!ReferenceEquals(annotationList, list) || syncingAnnotation || ContinuousBlocked || list.SelectedItem is not ImageThumbItem item) return;
            await MoveToAsync(item.Index);
            list.ScrollIntoView(item);
        };
        list.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (ReferenceEquals(annotationList, list) && list.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated) LoadAnnotationThumbs();
        };
        list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { if (ReferenceEquals(annotationList, list)) LoadAnnotationThumbs(); }));
        sidebar.OnlyAnnotatedChanged += async (_, _) => await ApplyAnnotationFilterAsync(sidebar, sidebar.OnlyAnnotated);
        columns.Children.Add(sidebar.View);
        annotationPanel = new AnnotationPanel(new AnnotationViewModel(new RemoteAnnotationClient(client, context.Target?.ResultId,
            context.DictionaryCache), context,
            continuousOperator ?? AnnotationOperatorSettings.Load(), AnnotationOperatorSettings.Save, connectionToken), Resources,
            () => ApplyAnnotationFilterAsync(sidebar, enabled: true));
        annotationPanel.WriteSucceeded += AnnotationWritten;
        annotationPanel.Model.PropertyChanged += (_, _) => RefreshContinuousChrome();
        var annotationSide = annotationPanel;
        Grid.SetColumn(annotationSide, 3);
        columns.Children.Add(annotationSide);
    }

    private async Task CopyImageAsync(RemoteEntry entry)
    {
        if (imageActionBusy || lifetime.IsCancellationRequested || ContinuousBlocked) return;
        imageActionBusy = true;
        Toast.Show(this, "正在准备 " + entry.Name, ToastKind.Info, 1200);
        try
        {
            await ImageClipboardHelper.CopyImageAsync(client, entry, lifetime.Token);
            Toast.Show(this, "已复制 " + entry.Name, ToastKind.Success);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Warning(ex, "图片复制失败；路径 {RemotePath}", entry.Path);
            Toast.Show(this, "复制失败：" + ex.Message, ToastKind.Danger, 4000);
        }
        finally { imageActionBusy = false; }
    }

    // ---------------- 标注模式：左栏图片列表 + 右栏标注面板 ----------------

    private async Task<bool> ApplyAnnotationFilterAsync(ImageAnnotationSidebar sidebar, bool enabled)
    {
        if (annotationWriting || ContinuousBlocked || lifetime.IsCancellationRequested)
        {
            sidebar.RestoreFilter(onlyAnnotated);
            return false;
        }
        if (enabled == onlyAnnotated) return true;
        var first = enabled && !thumbs[index].Annotated ? thumbs.FirstOrDefault(item => item.Annotated) : null;
        if (first is not null && !ConfirmDiscard("切图"))
        {
            sidebar.RestoreFilter(onlyAnnotated);
            return false;
        }
        if (lifetime.IsCancellationRequested || ContinuousBlocked || !ReferenceEquals(annotationList, sidebar.List)) return false;
        onlyAnnotated = enabled;
        syncingAnnotation = true;
        try { sidebar.ApplyFilter(enabled); }
        finally { syncingAnnotation = false; }
        if (first is not null)
        {
            navigation.TrySetIndex(first.Index);
            await ShowCurrentAsync();
            return !lifetime.IsCancellationRequested && !ContinuousBlocked && onlyAnnotated && ReferenceEquals(annotationList, sidebar.List)
                && index == first.Index;
        }
        SyncAnnotationSelection();
        UpdateNavigationArrows();
        return true;
    }

    private Task LoadAnnotationDictionaryAsync() => annotationPanel?.LoadAsync() ?? Task.CompletedTask;
    private Task LoadAnnotationForCurrentAsync()
    {
        annotationPanel?.SelectImage(images[index], index + 1, images.Length);
        return Task.CompletedTask;
    }

    private void LoadAnnotationThumbs()
    {
        if (annotationList is not null) LoadRealizedThumbs(annotationList);
    }

    private void SyncAnnotationSelection()
    {
        if (annotationList is null) return;
        syncingAnnotation = true;
        try
        {
            var current = thumbs[index];
            bool visible = !onlyAnnotated || current.Annotated;
            annotationList.SelectedItem = visible ? current : null;
            if (visible) annotationList.ScrollIntoView(current);
        }
        finally { syncingAnnotation = false; }
    }

    private void UseDarkTheme()
    {
        // 查看器始终使用深色主题，和 Windows 照片一致；不影响主程序的主题设置。
        string assembly = typeof(ImageViewer).Assembly.GetName().Name!;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Theme/TokensDark.xaml", UriKind.Absolute)
        });
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Theme/Controls.xaml", UriKind.Absolute)
        });
    }

    // 指针在图片区域内就保持两侧箭头可见：靠近边缘提亮到实体，离开窗口 0.9 秒后淡出。
    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        UpdatePixelPosition(e.GetPosition(image));
        var point = e.GetPosition(stage);
        double zone = Math.Clamp(stage.ActualWidth * 0.16, 96, 220);
        RevealArrow(previousArrow, point.X <= zone);
        RevealArrow(nextArrow, point.X >= stage.ActualWidth - zone);
    }

    private void Stage_MouseEnter(object sender, MouseEventArgs e)
    {
        UpdatePixelPosition(e.GetPosition(image));
        arrowHideTimer.Stop();
        SetArrowVisual(previousArrow, previousArrow.IsEnabled ? ArrowDimOpacity : 0);
        SetArrowVisual(nextArrow, nextArrow.IsEnabled ? ArrowDimOpacity : 0);
    }

    private void Stage_MouseLeave(object sender, MouseEventArgs e)
    {
        pixelNumbers.Text = "—, —";
        arrowHideTimer.Stop();
        arrowHideTimer.Start();
    }

    private void UpdatePixelPosition(Point point)
    {
        if (image.Source is BitmapSource bitmap
            && point.X >= 0 && point.Y >= 0 && point.X < bitmap.PixelWidth && point.Y < bitmap.PixelHeight)
        {
            pixelNumbers.Text = $"{(int)point.X}, {(int)point.Y}";
        }
        else pixelNumbers.Text = "—, —";
    }

    private void RevealArrow(Button arrow, bool near)
    {
        if (!arrow.IsEnabled) { SetArrowVisual(arrow, 0); return; }
        SetArrowVisual(arrow, near ? 1 : ArrowDimOpacity);
        if (near) arrowHideTimer.Stop();
    }

    private void SetArrowVisual(Button arrow, double target, int milliseconds = 120)
    {
        if (milliseconds <= 0)
        {
            arrow.BeginAnimation(OpacityProperty, null);
            arrow.Opacity = target;
            return;
        }
        arrow.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void ToggleThumbnails()
    {
        bool show = thumbBar.Visibility != Visibility.Visible;
        thumbBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        thumbToggle.ToolTip = show ? "隐藏缩略图" : "显示缩略图";
        if (show)
        {
            SyncThumbSelection();
            EnsureThumbsAround(index);
        }
    }

    private void ShowZoomPresets(Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (int percent in new[] { 800, 700, 600, 500, 400, 300, 200, 100, 75, 50, 25, 10 })
        {
            var item = new MenuItem { Header = percent + "%" };
            item.Click += (_, _) => { fitMode = false; ZoomAtCenter(percent / 100d); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ApplyPercentText()
    {
        if (ImageZoomState.TryParsePercent(percentBox.Text, out double target)) { fitMode = false; ZoomAtCenter(target); }
        else UpdateZoomUi();
    }

    private void UpdateZoomUi()
    {
        updatingZoom = true;
        try
        {
            int percent = (int)Math.Round(zoom * 100);
            if (!percentBox.IsKeyboardFocused) percentBox.Text = zoomState.FormatPercent();
            zoomSlider.Value = Math.Clamp(percent, 10, 800);
            // 实际大小/适应窗口可来回切换，按钮始终可点，不因到达 100% 而禁用。
            bool atActual = Math.Abs(zoom - 1) < 0.01;
            actualSizeButton.ToolTip = atActual ? "适应窗口" : "缩放到实际大小 (100%)";
            actualSizeIcon.Data = (Geometry)FindResource(atActual ? "IconFitGeometry" : "IconActualSizeGeometry");
        }
        finally { updatingZoom = false; }
    }

    private void SetZoom(double value, bool center)
    {
        ClearZoomAnimations();
        zoom = ImageZoomState.Clamp(value);
        scale.ScaleX = scale.ScaleY = zoom;
        if (center) CenterImage();
        UpdateZoomUi();
        UpdateCursor();
    }

    private void ClearZoomAnimations()
    {
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        translate.BeginAnimation(TranslateTransform.XProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private void CenterImage()
    {
        if (image.Source is not BitmapSource bitmap) return;
        translate.X = (canvas.ActualWidth - bitmap.PixelWidth * zoom) / 2;
        translate.Y = (canvas.ActualHeight - bitmap.PixelHeight * zoom) / 2;
    }

    private void ToggleActualSize()
    {
        // 100% 时回到适应窗口；其他比例时切到实际大小。
        if (Math.Abs(zoom - 1) < 0.01) FitToWindow();
        else { fitMode = false; SetZoom(1, center: true); }
    }

    private double FitZoom()
    {
        if (image.Source is not BitmapSource bitmap || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return 1;
        const double sideInset = 3;
        double availableWidth = canvas.ActualWidth - 2 * sideInset;
        return ImageZoomState.CalculateFitZoom(availableWidth, canvas.ActualHeight, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    private void FitToWindow()
    {
        if (image.Source is null) return;
        fitMode = true;
        SetZoom(FitZoom(), center: true);
    }

    private void ZoomAtCenter(double value, bool animate = true) => ZoomAt(new Point(canvas.ActualWidth / 2, canvas.ActualHeight / 2), value, animate);

    private void ZoomAt(Point anchor, double value, bool animate = true)
    {
        if (image.Source is null) return;
        double target = ImageZoomState.Clamp(value);
        if (Math.Abs(target - zoom) < 0.0001) return;
        // 用当前实际渲染值（可能正在动画中）计算锚点，连续滚轮不会跳变。
        double current = scale.ScaleX;
        double imageX = (anchor.X - translate.X) / current;
        double imageY = (anchor.Y - translate.Y) / current;
        double targetX = anchor.X - imageX * target;
        double targetY = anchor.Y - imageY * target;
        zoom = target;
        fitMode = false;
        if (animate)
        {
            var duration = TimeSpan.FromMilliseconds(140);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(target, duration) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(targetX, duration) { EasingFunction = ease });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetY, duration) { EasingFunction = ease });
        }
        else
        {
            ClearZoomAnimations();
            scale.ScaleX = scale.ScaleY = target;
            translate.X = targetX;
            translate.Y = targetY;
        }
        UpdateZoomUi();
        UpdateCursor();
    }

    private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (image.Source is null) return;
        double fit = FitZoom();
        // 滚轮缩小到适应窗口就停住；要继续缩小请点减号。
        if (e.Delta < 0 && zoom <= fit + 0.0001) { e.Handled = true; return; }
        double factor = e.Delta > 0 ? 1.15 : 1 / 1.15;
        double target = zoom * factor;
        if (e.Delta < 0) target = Math.Max(target, fit);
        ZoomAt(e.GetPosition(canvas), target);
        e.Handled = true;
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            e.Handled = true;
            if (Math.Abs(zoom - 1) < 0.01) FitToWindow();
            else { fitMode = false; SetZoom(1, center: true); }
            return;
        }
        if (image.Source is null) return;
        // 只有图片超出画布时才允许拖动，适应窗口状态下保持稳定。
        if (image.Source is BitmapSource bitmap && bitmap.PixelWidth * zoom <= canvas.ActualWidth + 1 && bitmap.PixelHeight * zoom <= canvas.ActualHeight + 1) return;
        dragging = true;
        dragStart = e.GetPosition(canvas);
        dragOriginX = translate.X;
        dragOriginY = translate.Y;
        canvas.CaptureMouse();
        canvas.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        Point point = e.GetPosition(canvas);
        translate.X = dragOriginX + point.X - dragStart.X;
        translate.Y = dragOriginY + point.Y - dragStart.Y;
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        dragging = false;
        canvas.ReleaseMouseCapture();
        UpdateCursor();
    }

    private void UpdateCursor()
    {
        if (image.Source is not BitmapSource bitmap) { canvas.Cursor = Cursors.Arrow; return; }
        bool overflows = bitmap.PixelWidth * zoom > canvas.ActualWidth + 1 || bitmap.PixelHeight * zoom > canvas.ActualHeight + 1;
        canvas.Cursor = overflows ? Cursors.Hand : Cursors.Arrow;
    }

    private void ToggleFullscreen()
    {
        fullscreen = !fullscreen;
        titleBar.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (fullscreen)
        {
            WindowState = WindowState.Maximized;
            fullscreenButton.ToolTip = "退出全屏 (Esc)";
            fullscreenIcon.Data = (Geometry)FindResource("IconCollapseGeometry");
        }
        else
        {
            WindowState = WindowState.Normal;
            fullscreenButton.ToolTip = "全屏 (F11)";
            fullscreenIcon.Data = (Geometry)FindResource("IconExpandGeometry");
        }
    }

    private bool ConfirmDiscard(string action)
    {
        if (annotation is null || !annotationDirty) return true;
        if (!Dialog.Confirm(this, $"当前图片的标注尚未提交，{action}后填写的内容会丢失。是否继续？", "未提交的标注")) return false;
        annotationPanel?.Model.DiscardDraft();
        return true;
    }

    public async Task MoveAsync(int direction)
    {
        int target = FindAdjacentImage(direction);
        if (target >= 0) await MoveToAsync(target);
    }

    private int FindAdjacentImage(int direction) =>
        navigation.FindAdjacentIndex(direction, target => thumbs[target].Annotated);

    private void UpdateNavigationArrows()
    {
        previousArrow.IsEnabled = navigation.CanMovePrevious(target => thumbs[target].Annotated);
        nextArrow.IsEnabled = navigation.CanMoveNext(target => thumbs[target].Annotated);
        if (!previousArrow.IsEnabled) SetArrowVisual(previousArrow, 0, 0);
        if (!nextArrow.IsEnabled) SetArrowVisual(nextArrow, 0, 0);
    }

    public async Task MoveToAsync(int target)
    {
        if (annotationWriting || ContinuousBlocked) { SyncAnnotationSelection(); SyncThumbSelection(); return; }
        if (target < 0 || target >= images.Length) return;
        if (target == index) { SyncThumbSelection(); return; }
        if (!ConfirmDiscard("切图")) { SyncAnnotationSelection(); SyncThumbSelection(); return; }
        if (!navigation.TrySetIndex(target)) return;
        await ShowCurrentAsync();
    }

    private void SyncThumbSelection()
    {
        thumbScrollTimer.Stop();
        syncingThumb = true;
        try
        {
            thumbList.SelectedIndex = index;
            if (index >= 0 && index < thumbs.Count) thumbList.ScrollIntoView(thumbs[index]);
        }
        finally { syncingThumb = false; }
    }

    private async void Thumb_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingThumb || thumbList.SelectedIndex < 0) return;
        await MoveToAsync(thumbList.SelectedIndex);
    }

    private void Thumb_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentWidth > 0) LoadRealizedThumbs();
    }

    private void Thumb_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        thumbScrollViewer ??= FindVisualChild<ScrollViewer>(thumbList);
        if (thumbScrollViewer is null) return;
        double step = e.Delta / 120d * 180d;
        StartThumbScroll(thumbScrollViewer.HorizontalOffset - step);
        e.Handled = true;
    }

    private void StartThumbScroll(double target)
    {
        if (thumbScrollViewer is null) return;
        thumbScrollFrom = thumbScrollViewer.HorizontalOffset;
        thumbScrollTo = Math.Clamp(target, 0, thumbScrollViewer.ScrollableWidth);
        thumbScrollElapsed = 0;
        thumbScrollTimer.Stop();
        thumbScrollTimer.Start();
    }

    private void TickThumbScroll()
    {
        if (thumbScrollViewer is null) { thumbScrollTimer.Stop(); return; }
        thumbScrollElapsed += 15;
        double t = Math.Min(1, thumbScrollElapsed / (double)ThumbScrollDuration);
        double eased = 1 - Math.Pow(1 - t, 3);
        thumbScrollViewer.ScrollToHorizontalOffset(thumbScrollFrom + (thumbScrollTo - thumbScrollFrom) * eased);
        if (t >= 1) thumbScrollTimer.Stop();
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private void LoadRealizedThumbs() => LoadRealizedThumbs(thumbList);

    private void LoadRealizedThumbs(ListBox list)
    {
        if (lifetime.IsCancellationRequested) return;
        foreach (var container in FindVisualChildren<ListBoxItem>(list))
            if (container.DataContext is ImageThumbItem item) EnsureThumb(item);
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }

    private void EnsureThumbsAround(int center) => EnsureThumbs(Math.Max(0, center - 6), center + 14);

    private void EnsureThumbs(int start, int end)
    {
        start = Math.Max(0, start);
        end = Math.Min(thumbs.Count - 1, end);
        for (int i = start; i <= end; i++) EnsureThumb(thumbs[i]);
    }

    private void EnsureThumb(ImageThumbItem item)
    {
        if (lifetime.IsCancellationRequested || continuousSession?.IsStopped == true) return;
        if (thumbService.TryGetCached(item.Path, out var cached)) { item.Thumbnail = cached; return; }
        if (imageLoader.TryGetCached(item.Path, out var full))
        {
            var thumb = ImageThumbnailService.CreateThumb(full);
            thumbService.SetCached(item.Path, thumb, () => item.Thumbnail = null);
            item.Thumbnail = thumb;
            return;
        }
        if (!thumbService.TryBeginLoad(item.Path)) return;
        item.Failed = false;
        _ = LoadThumbAsync(item);
    }

    private async Task LoadThumbAsync(ImageThumbItem item)
    {
        var service = thumbService;
        try
        {
            var bitmap = await service.LoadAsync(item.Path, () => item.Thumbnail = null);
            if (service == thumbService && bitmap is not null && service.TryGetCached(item.Path, out var current))
                item.Thumbnail = current;
        }
        catch { if (service == thumbService && !lifetime.IsCancellationRequested) item.Failed = true; }
    }

    private async Task ShowCurrentAsync()
    {
        if (lifetime.IsCancellationRequested || continuousSession?.IsStopped == true) return;
        if (continuousSession is not null)
        {
            continuousImageLoading = true; continuousError = ""; image.Source = null;
            RefreshContinuousChrome();
        }
        pixelNumbers.Text = "—, —";
        SyncAnnotationSelection();
        await LoadAnnotationForCurrentAsync();
        var previousCancel = loadCancel;
        loadCancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        previousCancel?.Cancel();
        previousCancel?.Dispose();
        var token = loadCancel.Token;
        int version = ++loadVersion;
        previousArrow.IsEnabled = nextArrow.IsEnabled = false;
        SyncThumbSelection();
        if (annotation is null) EnsureThumbsAround(index);
        titleText.Text = images[index].Name;
        titleText.ToolTip = CurrentPath;
        Title = images[index].Name + " - 图片查看 · " + serverLabel;
        // 切换图片时回到适应窗口，避免上一张的缩放比例影响下一张。
        fitMode = true;
        if (image.Source is null)
        {
            stageMessage.Text = "正在读取图片…";
            stageMessage.Visibility = Visibility.Visible;
        }
        try
        {
            var bitmap = await LoadImageAsync(CurrentPath, token);
            if (version != loadVersion || token.IsCancellationRequested || continuousSession?.IsStopped == true) return;
            bool firstImage = image.Source is null;
            image.Source = bitmap;
            if (firstImage && annotation?.OpenStartedAt is long started)
                Log.Debug("打开标注到首图显示耗时 {ElapsedMs} ms；目录 {RemoteDirectory}",
                    System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, annotation.FolderPath);
            image.Width = bitmap.PixelWidth;
            image.Height = bitmap.PixelHeight;
            stageMessage.Visibility = Visibility.Collapsed;
            FitToWindow();
            UpdateInfo(bitmap);
            StartPrefetch();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || lifetime.IsCancellationRequested || version != loadVersion) { }
        catch (Exception ex)
        {
            if (version != loadVersion || token.IsCancellationRequested) return;
            Log.Error(ex, "图片显示失败；路径 {RemotePath}", CurrentPath);
            formatText.Text = "图片读取失败：" + ex.Message;
            dimensionText.Text = "";
            sizeText.Text = "";
            stageMessage.Text = "图片读取失败";
            stageMessage.Visibility = Visibility.Visible;
        }
        finally
        {
            if (version == loadVersion)
            {
                if (continuousSession is not null)
                {
                    continuousImageLoading = false;
                    if (image.Source is null && !lifetime.IsCancellationRequested && !continuousSession.IsStopped)
                        continuousError = "当前批次图片加载失败，请点击重试";
                    RefreshContinuousChrome();
                }
                UpdateNavigationArrows();
            }
        }
    }

    private void UpdateInfo(BitmapSource bitmap)
    {
        formatText.Text = Path.GetExtension(CurrentPath).TrimStart('.').ToUpperInvariant();
        dimensionText.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight}";
        sizeText.Text = images[index].Length > 0 ? FormatSize(images[index].Length) : "";
        infoPanel.ToolTip = $"{images[index].Name}\n{annotation?.DisplayPath ?? CurrentPath}\n创建：{images[index].CreatedLocal:yyyy.MM.dd HH:mm}";
    }

    private Task<BitmapSource> LoadImageAsync(string path, CancellationToken ct) => imageLoader.GetAsync(path, ct);

    private void StartPrefetch() => imageLoader.Prefetch(new[] { index + 1, index - 1 }
        .Where(target => target >= 0 && target < images.Length).Select(target => images[target].Path));

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024d * 1024) return $"{bytes / 1024d:N1} KB";
        if (bytes < 1024d * 1024 * 1024) return $"{bytes / (1024d * 1024):N1} MB";
        return $"{bytes / (1024d * 1024 * 1024):N1} GB";
    }

    private Brush ThemeBrush(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    private Style? ThemeStyle(string key) => TryFindResource(key) as Style;
}

public sealed class ImageThumbItem(int index, RemoteEntry entry, int number) : INotifyPropertyChanged
{
    private BitmapSource? thumbnail;
    private bool failed;
    private bool annotated;
    public int Index { get; } = index;
    public string Path { get; } = entry.Path;
    public int Number { get; } = number;
    public string Tip { get; } = $"{number}. {entry.Name}\r\n{entry.CreatedLocal:yyyy.MM.dd HH:mm}\r\n{SizeText(entry.Length)}";
    /// <summary>标注模式左栏的两行文字。</summary>
    public string Caption => $"{Number:00}_{entry.Name}";
    public string Detail => $"{SizeText(entry.Length)} · {entry.ModifiedLocal:MM-dd HH:mm}".TrimStart(' ', '·');
    /// <summary>标注模式左栏的「已标注」角标。</summary>
    public bool Annotated
    {
        get => annotated;
        set
        {
            if (annotated == value) return;
            annotated = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Annotated)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeVisibility)));
        }
    }
    public Visibility BadgeVisibility => annotated ? Visibility.Visible : Visibility.Collapsed;
    public BitmapSource? Thumbnail
    {
        get => thumbnail;
        set
        {
            if (ReferenceEquals(thumbnail, value)) return;
            thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasThumbnail)));
        }
    }
    public bool HasThumbnail => thumbnail is not null;
    public bool Failed
    {
        get => failed;
        set
        {
            if (failed == value) return;
            failed = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Failed)));
        }
    }
    private static string SizeText(long bytes)
    {
        if (bytes <= 0) return "";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024d * 1024) return $"{bytes / 1024d:N1} KB";
        if (bytes < 1024d * 1024 * 1024) return $"{bytes / (1024d * 1024):N1} MB";
        return $"{bytes / (1024d * 1024 * 1024):N1} GB";
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}
