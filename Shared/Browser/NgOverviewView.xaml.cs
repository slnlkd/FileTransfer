using System.Globalization;
using System.Windows.Controls.Primitives;
using Serilog;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>NG 进度的控件和交互；网络查询、连接身份及文件/标注操作由浏览器宿主负责。</summary>
public partial class NgOverviewView : UserControl
{
    private readonly DispatcherTimer dateQueryTimer = new() { Interval = TimeSpan.FromMilliseconds(1) };
    private bool settingDateRange;
    private int scheduledSession;
    private string? scheduledPath;
    public NgProgressViewModel Model { get; } = new();
    private (DateTime? Start, DateTime? End)? originalRange;
    private Window? flyoutOwner;
    public string StartText => (originalRange is { } r ? r.Start : NgStartDate.SelectedDate)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public string EndText => (originalRange is { } r ? r.End : NgEndDate.SelectedDate)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private int sessionVersion;
    public int SessionVersion
    {
        get => sessionVersion;
        set
        {
            if (sessionVersion == value) return;
            CloseFlyouts();
            sessionVersion = value;
            ClearSelection(resetOffsets: true);
        }
    }
    public bool CanCopyBatch { get; set; }

    public event EventHandler? QueryRequested;
    public event EventHandler? ReturnRequested;
    internal event EventHandler? LayoutChanged;
    public event EventHandler<NgBatchRequestEventArgs>? BatchOpenRequested;
    public event EventHandler<NgBatchRequestEventArgs>? BatchCopyRequested;
    public event EventHandler<NgDayRequestEventArgs>? DayAnnotationRequested;
    public event EventHandler<NgPageAnnotationRequestEventArgs>? PageAnnotationRequested;

    public NgOverviewView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => PositionRange();
        dateQueryTimer.Tick += (_, _) =>
        {
            dateQueryTimer.Stop();
            if (scheduledSession == SessionVersion && scheduledPath == Model.Path) RequestQuery();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { CloseFlyouts(); dateQueryTimer.Stop(); StopPreview(); }
            else if (IsLoaded) UpdatePreview();
        };
        Loaded += (_, _) => UpdatePreview();
        Unloaded += (_, _) =>
        {
            CloseFlyouts();
            StopPreview();
            dateQueryTimer.Stop();
            Model.CancelPendingQuery();
            Model.CancelReconcile();
        };
    }

    public void EnsureDefaultDates(DateTime today)
    {
        var range = NgProgressViewModel.GetDatePreset(6, today);
        settingDateRange = true;
        try
        {
            NgEndDate.SelectedDate ??= range.End;
            NgStartDate.SelectedDate ??= range.Start;
        }
        finally { settingDateRange = false; }
    }

    public void ResetResult(string message)
    {
        Model.Invalidate(message);
        Render(keepScroll: true);
    }

    internal void RenderQuery(bool background)
    {
        // 只有主动查询重读批次目录。标注回写、筛选和明细切换复用当前批次。
        if (!background) StopPreview();
        Render(keepScroll: true);
    }

    public void Render(bool keepScroll)
    {
        NgOverviewDays.ItemsSource = Model.HasResult ? Model.Rows : null;
        int pending = Model.HasResult ? Model.Pending : 0;
        NgPageAnnotationButton.IsEnabled = pending > 0;
        NgPageAnnotationButton.ToolTip = pending > 0
            ? $"连续标注所选日期范围内全部 {pending} 批未标注，包含折叠日期"
            : "当前页面没有可连续标注的批次";
        StatisticsButton.IsEnabled = Model.HasResult;
        if (!Model.HasResult && NgStatisticsPanel.IsVisible) CloseFlyouts();
        StatisticsRange.Text = Model.StatisticsLabel;
        var rows = Model.Statistics.Select(row => (row.EquipmentType, Annotated: (long)row.Annotated, Unannotated: (long)row.Unannotated)).ToList();
        long done = rows.Sum(row => row.Annotated);
        long pendingCount = rows.Sum(row => row.Unannotated);
        static string Rate(long done, long pending) => done + pending == 0 ? "—" : $"{100.0 * done / (done + pending):0.#}%";
        TotalDone.Text = done.ToString("N0");
        TotalPending.Text = pendingCount.ToString("N0");
        TotalRate.Text = Rate(done, pendingCount);
        StatisticsBody.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NgEquipmentStatistics.ItemsSource = rows.Select(row => new
        {
            row.EquipmentType, row.Annotated, row.Unannotated,
            Percent = 100.0 * row.Annotated / Math.Max(1, row.Annotated + row.Unannotated),
            Rate = Rate(row.Annotated, row.Unannotated)
        }).ToArray();
        NgStatisticsStatus.Text = Model.StatisticsStatus;
        NgStatisticsStatus.Visibility = string.IsNullOrEmpty(Model.StatisticsStatus) ? Visibility.Collapsed : Visibility.Visible;
        NgOverviewMessage.Text = Model.Message;
        NgOverviewMessage.Visibility = Model.Message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!keepScroll) NgOverviewScroll.ScrollToTop();
        if (!Model.HasResult) { ClearSelection(resetOffsets: true); return; }
        if (selectedBatch is not null)
        {
            selectedBatch = Model.Rows.SelectMany(row => row.VisibleBatches).FirstOrDefault(b => b.Path == selectedBatch.Path);
            if (selectedBatch is null || !IsSelectedDayExpanded()) ClearSelection();
            else UpdateGalleryLayout();
        }
    }

    public async Task<bool> FocusBatchAsync(RemoteNgBatch batch)
    {
        if (!Model.HasResult || !IsVisible || !IsEnabled) return false;
        var rows = NgOverviewDays.ItemsSource as IEnumerable<NgDayRow>;
        var day = rows?.FirstOrDefault(item => item.VisibleBatches.Any(candidate => candidate.Path == batch.Path));
        if (day is null) return false;
        int session = SessionVersion;
        string from = StartText, to = EndText;
        NgOverviewDays.UpdateLayout();
        var container = NgOverviewDays.ItemContainerGenerator.ContainerFromItem(day);
        if (container is null || FindVisualChild<Expander>(container) is not { } expander) return false;
        expander.IsExpanded = true;
        Model.RememberExpanded(day.Date, true);
        return await Dispatcher.InvokeAsync(() =>
        {
            if (session != SessionVersion || from != StartText || to != EndText || !IsVisible || !IsEnabled
                || !ReferenceEquals(rows, NgOverviewDays.ItemsSource)
                || !ReferenceEquals(container, NgOverviewDays.ItemContainerGenerator.ContainerFromItem(day))) return false;
            NgOverviewDays.UpdateLayout();
            var button = FindVisualChild<Button>(expander, item => item.DataContext is RemoteNgBatch candidate && candidate.Path == batch.Path);
            if (button is null) return false;
            if (createPreview is not null) SelectBatch(batch, button);
            button.BringIntoView();
            button.Focus();
            return true;
        }, DispatcherPriority.Loaded);
    }

    private void NgOverviewReturn_Click(object sender, RoutedEventArgs e)
    {
        if (IsEnabled) ReturnRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NgOverviewQuery_Click(object sender, RoutedEventArgs e)
    {
        RequestQuery();
    }

    private void RequestQuery()
    {
        dateQueryTimer.Stop();
        if (IsLoaded && IsVisible && IsEnabled) QueryRequested?.Invoke(this, EventArgs.Empty);
    }

    public static readonly DependencyProperty ProgressWidthProperty =
        DependencyProperty.Register(nameof(ProgressWidth), typeof(double), typeof(NgOverviewView), new PropertyMetadata(112d));
    public double ProgressWidth => (double)GetValue(ProgressWidthProperty);
    public static readonly DependencyProperty WeekdayVisibilityProperty =
        DependencyProperty.Register(nameof(WeekdayVisibility), typeof(Visibility), typeof(NgOverviewView), new PropertyMetadata(Visibility.Visible));
    public Visibility WeekdayVisibility => (Visibility)GetValue(WeekdayVisibilityProperty);

    private void DayList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        SetValue(WeekdayVisibilityProperty, e.NewSize.Width < 410 ? Visibility.Collapsed : Visibility.Visible);
        SetValue(ProgressWidthProperty, Math.Clamp(e.NewSize.Width - 300, 0, 176));
    }

    private void ToggleFlyout(bool dates)
    {
        bool open = dates ? originalRange.HasValue : NgStatisticsPanel.Visibility == Visibility.Visible;
        CloseFlyouts();
        var anchor = dates ? RangeButton : StatisticsButton;
        if (open) { anchor.Focus(); return; }
        Selector.SetIsSelected(anchor, true);
        flyoutOwner = Window.GetWindow(this);
        if (flyoutOwner != null)
        {
            flyoutOwner.PreviewMouseDown += OutsideClick;
            flyoutOwner.PreviewKeyDown += EscapeFlyout;
            flyoutOwner.Deactivated += OwnerDeactivated;
        }
        if (dates)
        {
            originalRange = (NgStartDate.SelectedDate, NgEndDate.SelectedDate);
            RangeArrow.RenderTransform = new RotateTransform(180);
            RangeEditor.Visibility = Visibility.Visible;
            PositionRange();
            NgStartDate.Focus();
        }
        else
        {
            NgStatisticsPanel.Visibility = Visibility.Visible;
            NgStatisticsPanel.Focus();
        }
    }

    private void PositionRange()
    {
        if (originalRange is null) return;
        double x = RangeButton.TranslatePoint(new Point(), this).X - 10;
        RangeEditor.Margin = new Thickness(Math.Clamp(x, 0, Math.Max(0, ActualWidth - 360)), 0, 0, 0);
    }

    private void OutsideClick(object sender, MouseButtonEventArgs e)
    {
        if (NgStartDate.IsDropDownOpen || NgEndDate.IsDropDownOpen) return;
        if (originalRange.HasValue ? RangeEditor.IsMouseOver || RangeButton.IsMouseOver
            : NgStatisticsPanel.IsMouseOver || StatisticsButton.IsMouseOver) return;
        CloseFlyouts();
    }

    private void OwnerDeactivated(object? sender, EventArgs e) => CloseFlyouts();

    private void EscapeFlyout(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || NgStartDate.IsDropDownOpen || NgEndDate.IsDropDownOpen) return;
        var anchor = originalRange.HasValue ? RangeButton : StatisticsButton;
        CloseFlyouts();
        anchor.Focus();
        e.Handled = true;
    }

    private void CloseFlyouts()
    {
        if (flyoutOwner != null)
        {
            flyoutOwner.PreviewMouseDown -= OutsideClick;
            flyoutOwner.PreviewKeyDown -= EscapeFlyout;
            flyoutOwner.Deactivated -= OwnerDeactivated;
            flyoutOwner = null;
        }
        NgStatisticsPanel.Visibility = Visibility.Collapsed;
        Selector.SetIsSelected(StatisticsButton, false);
        Selector.SetIsSelected(RangeButton, false);
        RangeEditor.Visibility = Visibility.Hidden;
        RangeArrow.RenderTransform = Transform.Identity;
        if (originalRange is not { } saved) return;
        NgStartDate.IsDropDownOpen = NgEndDate.IsDropDownOpen = false;
        NgStartDate.SelectedDate = saved.Start;
        NgEndDate.SelectedDate = saved.End;
        originalRange = null;
    }

    private void Statistics_Click(object sender, RoutedEventArgs e) => ToggleFlyout(false);
    private void Range_Click(object sender, RoutedEventArgs e) => ToggleFlyout(true);
    private void ApplyRange_Click(object sender, RoutedEventArgs e)
    {
        if (NgStartDate.SelectedDate is DateTime start && NgEndDate.SelectedDate is DateTime end)
            QueryRange(start, end);
    }

    private void NgOverviewThreeDays_Click(object sender, RoutedEventArgs e)
    {
        var range = NgProgressViewModel.GetDatePreset(2, DateTime.Today);
        QueryRange(range.Start, range.End);
    }

    private void NgOverviewToday_Click(object sender, RoutedEventArgs e)
    {
        var today = DateTime.Today;
        QueryRange(today, today);
    }
    private void NgOverviewLastWeek_Click(object sender, RoutedEventArgs e)
    {
        var range = NgProgressViewModel.GetDatePreset(6, DateTime.Today);
        QueryRange(range.Start, range.End);
    }
    private void QueryRange(DateTime start, DateTime end)
    {
        if (!IsEnabled) return;
        CloseFlyouts();
        settingDateRange = true;
        try
        {
            NgStartDate.SelectedDate = start;
            NgEndDate.SelectedDate = end;
        }
        finally { settingDateRange = false; }
        RequestQuery();
    }

    private void NgOverviewDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (NgTodayButton is null || NgLastWeekButton is null) return;
        var start = NgStartDate.SelectedDate;
        var end = NgEndDate.SelectedDate;
        if (originalRange is null) RangeLabel.Text = start.HasValue && end.HasValue ? $"{start:yyyy/MM/dd} – {end:yyyy/MM/dd}" : "选择日期";
        var today = DateTime.Today;
        var range = NgProgressViewModel.GetDatePreset(6, today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgTodayButton, start == today && end == today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgLastWeekButton, start == range.Start && end == range.End);
        var threeDays = NgProgressViewModel.GetDatePreset(2, today);
        Selector.SetIsSelected(NgThreeDaysButton, start == threeDays.Start && end == threeDays.End);
        ApplyRange.IsEnabled = start <= end;
        if (originalRange.HasValue || settingDateRange || NgOverviewDays is null || !IsLoaded || !IsVisible) return;
        ResetResult("正在查询…");
        dateQueryTimer.Stop();
        if (!IsEnabled) return;
        scheduledSession = SessionVersion;
        scheduledPath = Model.Path;
        dateQueryTimer.Start();
    }

    public static readonly DependencyProperty IsDetailsProperty =
        DependencyProperty.Register(nameof(IsDetails), typeof(bool), typeof(NgOverviewView), new PropertyMetadata(false));
    public bool IsDetails => (bool)GetValue(IsDetailsProperty);

    private Func<RemoteNgBatch, int, NgBatchPreview?>? createPreview;
    private Func<string, CancellationToken, Task<RemoteEntry[]>>? listImages;
    private RemoteNgBatch? selectedBatch;
    private Button? selectedRow;
    private NgBatchPreview? preview;
    // 视图切换时只保留当前批次的目录项，不保留隐藏窗格的位图。
    private RemoteEntry[]? savedListing;
    private bool galleryEnabled = true;
    private const double DetailListWidth = 320;
    private double detailOffset, cardOffset;

    internal void EnableFilesPreview(Func<RemoteNgBatch, int, NgBatchPreview?> create,
        Func<string, CancellationToken, Task<RemoteEntry[]>> list)
    {
        createPreview = create;
        listImages = list;
        ViewSwitcher.Visibility = Visibility.Visible;
    }

    internal void SetSharedFooter(UIElement? footer)
    {
        PaneFooterHost.Child = footer;
        PaneFooterHost.Visibility = footer is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal bool HasSharedFooter(UIElement footer) => ReferenceEquals(PaneFooterHost.Child, footer);

    private void ViewMode_Click(object sender, RoutedEventArgs e)
    {
        if (IsDetails == (sender == ViewMode)) return;
        SetDetails(sender == ViewMode);
    }

    internal void SetDetails(bool details)
    {
        if (IsDetails == details) return;
        if (IsDetails) detailOffset = NgOverviewScroll.VerticalOffset;
        else cardOffset = NgOverviewScroll.VerticalOffset;
        selectedRow = null;
        SetValue(IsDetailsProperty, details);
        DetailHeader.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        Selector.SetIsSelected(MatrixMode, !details);
        Selector.SetIsSelected(ViewMode, details);
        NgOverviewDays.Margin = details ? new Thickness(0, 0, 0, 4) : new Thickness(12, 0, 8, 0);
        UpdateGalleryLayout();
        NgOverviewScroll.ScrollToVerticalOffset(details ? detailOffset : cardOffset);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void GalleryToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!GalleryToggle.IsEnabled) return;
        if (!IsDetails)
        {
            galleryEnabled = true;
            SetDetails(true);
            return;
        }
        galleryEnabled = !galleryEnabled;
        UpdateGalleryLayout();
    }

    private void UpdateGalleryLayout()
    {
        bool details = IsDetails;
        bool canPreview = selectedBatch is { Annotated: true } && IsSelectedDayExpanded();
        bool show = details && canPreview && galleryEnabled;
        OpenSelection.Visibility = selectedBatch is null ? Visibility.Collapsed : Visibility.Visible;
        string action = selectedBatch is { Annotated: true } ? "查看标注" : "开始标注";
        OpenSelection.ToolTip = $"{action} (Enter)";
        System.Windows.Automation.AutomationProperties.SetName(OpenSelection, action);
        GalleryToggle.Visibility = details || canPreview ? Visibility.Visible : Visibility.Collapsed;
        GalleryToggle.IsEnabled = canPreview;
        Selector.SetIsSelected(GalleryToggle, show);
        System.Windows.Automation.AutomationProperties.SetName(GalleryToggle, show ? "收起预览" : "图片预览");
        GalleryToggle.ToolTip = !canPreview
            ? (selectedBatch is null ? "请选择已标注批次查看图片" : "此批次尚未标注，暂无标注图片")
            : (show ? "收起右侧标注图片" : "预览当前批次的标注图片");
        ListColumn.Width = details
            ? (show ? new GridLength(DetailListWidth + 4) : new GridLength(1, GridUnitType.Star))
            : new GridLength(1, GridUnitType.Star);
        GalleryColumn.Width = show ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Gallery.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ListPane.BorderThickness = details ? new Thickness(1) : new Thickness(0);
        ListPane.CornerRadius = details ? new CornerRadius(8) : new CornerRadius(0);
        if (details) ListPane.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        else ListPane.Background = Brushes.Transparent;
        ListPane.Margin = details ? new Thickness(4, 4, show ? 0 : 4, 5) : new Thickness(0);
        if (show) UpdatePreview();
        else StopPreview(keepListing: details && galleryEnabled && selectedBatch is { Annotated: true });
    }

    private bool IsSelectedDayExpanded() => selectedBatch is { } batch && IsDayExpanded(batch);

    private bool IsDayExpanded(RemoteNgBatch batch) =>
        Model.Rows.Any(row => row.IsExpanded && row.VisibleBatches.Any(item => item.Path == batch.Path));

    private void Day_Collapsed(object sender, RoutedEventArgs e)
    {
        if (sender is Expander { DataContext: NgDayRow day } && selectedBatch is { } batch
            && day.VisibleBatches.Any(item => item.Path == batch.Path))
            ClearSelection();
    }

    private static void Mark(ref Button? previous, Button button)
    {
        if (previous is not null) Selector.SetIsSelected(previous, false);
        Selector.SetIsSelected(button, true);
        previous = button;
    }

    private void Detail_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RemoteNgBatch batch } row && batch.Path == selectedBatch?.Path)
            Mark(ref selectedRow, row);
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (createPreview is null) NgBatch_Click(sender, e);
        else Detail_Click(sender, e);
    }

    private void OpenSelection_Click(object sender, RoutedEventArgs e)
    {
        if (selectedBatch is { } batch && IsSelectedDayExpanded())
            BatchOpenRequested?.Invoke(this, new(batch, SessionVersion));
    }

    private void Detail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RemoteNgBatch batch } row) SelectBatch(batch, row);
    }

    private void SelectBatch(RemoteNgBatch batch, Button row)
    {
        Mark(ref selectedRow, row);
        if (selectedBatch?.Path == batch.Path)
        {
            UpdateGalleryLayout();
            return;
        }
        StopPreview();
        selectedBatch = batch;
        UpdateGalleryLayout();
    }

    private void Detail_Open(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && createPreview is not null) NgBatch_Click(sender, e);
    }

    private void Detail_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        NgBatch_Click(sender, e);
    }

    private void ClearSelection(bool resetOffsets = false)
    {
        if (resetOffsets) detailOffset = cardOffset = 0;
        if (selectedRow is not null) Selector.SetIsSelected(selectedRow, false);
        selectedRow = null;
        selectedBatch = null;
        UpdateGalleryLayout();
    }

    private void StopPreview(bool keepListing = false)
    {
        if (!keepListing) savedListing = null;
        var old = preview;
        preview = null;
        old?.Dispose();
        ResetPreviewImage();
        ResetPreviewMeta();
        GalleryState.Visibility = Visibility.Visible;
        GalleryMessage.Text = "选择批次查看图片";
        GalleryMessage.Visibility = Visibility.Visible;
        RetryGallery.Visibility = Visibility.Collapsed;
    }

    private void RetryGallery_Click(object sender, RoutedEventArgs e)
    {
        StopPreview();
        UpdatePreview();
    }

    private async void UpdatePreview()
    {
        if (!IsDetails || !galleryEnabled || !IsLoaded || !IsVisible || Gallery.Visibility != Visibility.Visible
            || selectedBatch is not { Annotated: true } batch || !IsDayExpanded(batch)
            || listImages is null || preview?.Path == batch.Path) return;
        var current = preview = createPreview?.Invoke(batch, SessionVersion);
        if (current is null) return;
        ResetPreviewImage();
        ResetPreviewMeta();
        MetaBatch.Text = batch.Name;
        GalleryState.Visibility = Visibility.Visible;
        GalleryMessage.Text = "正在读取标注图片…";
        GalleryMessage.Visibility = Visibility.Visible;
        RetryGallery.Visibility = Visibility.Collapsed;
        try
        {
            if (savedListing is not null) current.SetImages(savedListing);
            else await current.LoadAsync(listImages);
            if (current != preview) return;
            savedListing = current.Images;
            await current.EnsurePreferredAsync();
            if (current != preview) return;
            var target = current.PreferredEntry;
            if (target is null)
            {
                UpdatePreviewMeta(batch, null, current.PreferredAnnotation);
                GalleryMessage.Text = "此批次没有图片";
                return;
            }
            UpdatePreviewMeta(batch, target, current.PreferredAnnotation);
            var bitmap = await current.ShowFullAsync(target.Path);
            if (current != preview || bitmap is null) return;
            PreviewImage.Source = bitmap;
            FitPreviewImage();
            GalleryState.Visibility = Visibility.Collapsed;
            GalleryMessage.Text = "";
        }
        catch (Exception ex)
        {
            if (current != preview) return;
            Log.Warning(ex, "读取 NG 批次图片列表失败");
            ResetPreviewImage();
            ResetPreviewMeta();
            MetaBatch.Text = batch.Name;
            GalleryState.Visibility = Visibility.Visible;
            GalleryMessage.Text = "无法读取标注图片";
            GalleryMessage.Visibility = Visibility.Visible;
            RetryGallery.Visibility = Visibility.Visible;
        }
    }

    private void ResetPreviewImage()
    {
        PreviewImage.Source = null;
        PreviewImage.Width = double.NaN;
        PreviewImage.Height = double.NaN;
        PreviewImage.Clip = null;
    }

    private void PreviewHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitPreviewImage();

    private void FitPreviewImage()
    {
        if (PreviewImage.Source is not BitmapSource source || source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            PreviewImage.Width = double.NaN;
            PreviewImage.Height = double.NaN;
            PreviewImage.Clip = null;
            return;
        }
        double availableWidth = PreviewHost.ActualWidth, availableHeight = PreviewHost.ActualHeight;
        if (availableWidth <= 0 || availableHeight <= 0) return;
        double scale = Math.Min(availableWidth / source.PixelWidth, availableHeight / source.PixelHeight);
        double width = source.PixelWidth * scale, height = source.PixelHeight * scale;
        PreviewImage.Width = width;
        PreviewImage.Height = height;
        PreviewImage.Clip = new RectangleGeometry(new Rect(0, 0, width, height), 4, 4);
    }

    private void ResetPreviewMeta()
    {
        MetaBatch.Text = "";
        MetaImage.Text = "";
        MetaImage.Visibility = Visibility.Collapsed;
        MetaCategory.Text = "";
        MetaCategory.ToolTip = null;
        MetaCategorySeparator.Visibility = Visibility.Collapsed;
        MetaCategoryLabel.Visibility = Visibility.Collapsed;
        MetaCategory.Visibility = Visibility.Collapsed;
        MetaNote.Text = "";
        MetaNote.ToolTip = null;
        MetaNoteSeparator.Visibility = Visibility.Collapsed;
        MetaNoteLabel.Visibility = Visibility.Collapsed;
        MetaNote.Visibility = Visibility.Collapsed;
    }

    private void UpdatePreviewMeta(RemoteNgBatch batch, RemoteEntry? entry, RemoteAnnotation? annotation)
    {
        MetaBatch.Text = batch.Name;
        string imageName = entry?.Name ?? "";
        MetaImage.Text = imageName;
        MetaImage.Visibility = imageName.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        string category = annotation?.CategoryName?.Trim() ?? "";
        bool hasCategory = category.Length > 0;
        MetaCategory.Text = category;
        MetaCategory.ToolTip = hasCategory ? category : null;
        MetaCategorySeparator.Visibility = hasCategory ? Visibility.Visible : Visibility.Collapsed;
        MetaCategoryLabel.Visibility = hasCategory ? Visibility.Visible : Visibility.Collapsed;
        MetaCategory.Visibility = hasCategory ? Visibility.Visible : Visibility.Collapsed;
        string note = annotation?.Note?.Trim() ?? "";
        bool hasNote = note.Length > 0;
        MetaNote.Text = note;
        MetaNote.ToolTip = hasNote ? note : null;
        MetaNoteSeparator.Visibility = hasNote ? Visibility.Visible : Visibility.Collapsed;
        MetaNoteLabel.Visibility = hasNote ? Visibility.Visible : Visibility.Collapsed;
        MetaNote.Visibility = hasNote ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NgBatch_Click(object sender, RoutedEventArgs e)
    {
        if (!IsEnabled || sender is not Button { DataContext: RemoteNgBatch batch } row) return;
        if (createPreview is not null) SelectBatch(batch, row);
        BatchOpenRequested?.Invoke(this, new(batch, SessionVersion));
    }

    private void ContinuousDay_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsEnabled && sender is FrameworkElement { DataContext: NgDayRow { CanStartContinuous: true } day })
            DayAnnotationRequested?.Invoke(this, new(day.Date, SessionVersion));
    }

    private void ContinuousPage_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!NgPageAnnotationButton.IsEnabled || !IsVisible) return;
        var batches = Model.Rows.SelectMany(day => day.VisibleBatches).Where(batch => !batch.Annotated).ToArray();
        if (batches.Length > 0) PageAnnotationRequested?.Invoke(this, new(batches, SessionVersion));
    }

    private void NgBatch_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (!IsEnabled || !CanCopyBatch || sender is not Button { DataContext: RemoteNgBatch batch } card)
        {
            e.Handled = true;
            return;
        }
        int session = SessionVersion;
        var copy = BrowserMenuHelper.CreateMenuItem(this, "复制文件夹", "IconRestoreGeometry");
        copy.Click += (_, _) =>
        {
            if (session == SessionVersion && IsEnabled && CanCopyBatch)
                BatchCopyRequested?.Invoke(this, new(batch, session));
        };
        card.ContextMenu = new ContextMenu { Items = { copy } };
    }

    private static T? FindVisualChild<T>(DependencyObject parent, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found && (predicate is null || predicate(found))) return found;
            if (FindVisualChild(child, predicate) is { } nested) return nested;
        }
        return null;
    }
}

public sealed class NgBatchRequestEventArgs(RemoteNgBatch batch, int sessionVersion) : EventArgs
{
    public RemoteNgBatch Batch { get; } = batch;
    public int SessionVersion { get; } = sessionVersion;
}

public sealed class NgDayRequestEventArgs(DateTime date, int sessionVersion) : EventArgs
{
    public DateTime Date { get; } = date.Date;
    public int SessionVersion { get; } = sessionVersion;
}

public sealed class NgPageAnnotationRequestEventArgs(IReadOnlyList<RemoteNgBatch> batches, int sessionVersion) : EventArgs
{
    public IReadOnlyList<RemoteNgBatch> Batches { get; } = batches;
    public int SessionVersion { get; } = sessionVersion;
}
