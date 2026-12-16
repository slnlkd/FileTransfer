using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    public string StartText => NgStartDate.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public string EndText => NgEndDate.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    public bool ShowsAnnotatedOnly => NgDoneFilter.IsChecked == true;
    public int SessionVersion { get; set; }
    public bool CanCopyBatch { get; set; }

    public event EventHandler? QueryRequested;
    public event EventHandler? ReturnRequested;
    public event EventHandler<NgBatchRequestEventArgs>? BatchOpenRequested;
    public event EventHandler<NgBatchRequestEventArgs>? BatchCopyRequested;
    public event EventHandler<NgDayRequestEventArgs>? DayAnnotationRequested;
    public event EventHandler<NgPageAnnotationRequestEventArgs>? PageAnnotationRequested;

    public NgOverviewView()
    {
        InitializeComponent();
        // 同一窗口可放置多个浏览器，命名筛选组不能跨组件互相排斥。
        string group = "NgOverviewStatus_" + Guid.NewGuid().ToString("N");
        NgAllFilter.GroupName = NgPendingFilter.GroupName = NgDoneFilter.GroupName = group;
        dateQueryTimer.Tick += (_, _) =>
        {
            dateQueryTimer.Stop();
            if (scheduledSession == SessionVersion && scheduledPath == Model.Path) RequestQuery();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) dateQueryTimer.Stop(); };
        Unloaded += (_, _) => { dateQueryTimer.Stop(); Model.CancelPendingQuery(); Model.CancelReconcile(); };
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

    public void Render(bool keepScroll)
    {
        if (Model.HasResult)
            Model.SetFilter(NgPendingFilter.IsChecked == true ? NgProgressFilter.Pending
                : ShowsAnnotatedOnly ? NgProgressFilter.Annotated : NgProgressFilter.All);
        NgOverviewDays.ItemsSource = Model.HasResult ? Model.Rows : null;
        NgAllCount.Text = Model.HasResult ? $" {Model.Total}" : "";
        NgPendingCount.Text = Model.HasResult ? $" {Model.Pending}" : "";
        NgDoneCount.Text = Model.HasResult ? $" {Model.Annotated}" : "";
        int pending = Model.HasResult && !ShowsAnnotatedOnly ? Model.Pending : 0;
        NgPageAnnotationButton.IsEnabled = pending > 0;
        NgPageAnnotationButton.ToolTip = pending > 0
            ? $"连续标注当前页面 · {pending} 批未标注"
            : "当前页面没有可连续标注的批次";
        NgStatisticsPanel.Visibility = Model.HasResult ? Visibility.Visible : Visibility.Collapsed;
        NgStatisticsPanel.ToolTip = $"{Model.StatisticsLabel}，按全机台对线记录统计，包含没有截图文件夹的批次。下方仅列出当前机台能匹配到截图文件夹的批次。";
        NgEquipmentStatistics.ItemsSource = Model.Statistics;
        NgStatisticsStatus.Text = Model.StatisticsStatus;
        NgOverviewMessage.Text = Model.Message;
        NgOverviewMessage.Visibility = Model.Message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!keepScroll) NgOverviewScroll.ScrollToTop();
    }

    public async Task<bool> FocusBatchAsync(RemoteNgBatch batch)
    {
        if (!Model.HasResult || ShowsAnnotatedOnly || !IsVisible || !IsEnabled) return false;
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
        settingDateRange = true;
        try
        {
            NgStartDate.SelectedDate = start;
            NgEndDate.SelectedDate = end;
        }
        finally { settingDateRange = false; }
        RequestQuery();
    }

    private void NgOverviewFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (NgOverviewDays is not null && Model.HasResult && Visibility == Visibility.Visible) Render(keepScroll: false);
    }

    private void NgOverviewDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (NgTodayButton is null || NgLastWeekButton is null) return;
        var start = NgStartDate.SelectedDate;
        var end = NgEndDate.SelectedDate;
        var today = DateTime.Today;
        var range = NgProgressViewModel.GetDatePreset(6, today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgTodayButton, start == today && end == today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgLastWeekButton, start == range.Start && end == range.End);
        if (settingDateRange || NgOverviewDays is null || !IsLoaded || !IsVisible) return;
        ResetResult("正在查询…");
        dateQueryTimer.Stop();
        if (!IsEnabled) return;
        scheduledSession = SessionVersion;
        scheduledPath = Model.Path;
        dateQueryTimer.Start();
    }

    private void NgBatch_Click(object sender, RoutedEventArgs e)
    {
        if (IsEnabled && sender is FrameworkElement { DataContext: RemoteNgBatch batch })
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
