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
    public NgProgressViewModel Model { get; } = new();
    public string StartText => NgStartDate.Text;
    public string EndText => NgEndDate.Text;
    public bool ShowsAnnotatedOnly => NgDoneFilter.IsChecked == true;
    public int SessionVersion { get; set; }
    public bool CanCopyBatch { get; set; }

    public event EventHandler? QueryRequested;
    public event EventHandler? ReturnRequested;
    public event EventHandler<NgBatchRequestEventArgs>? BatchOpenRequested;
    public event EventHandler<NgBatchRequestEventArgs>? BatchCopyRequested;
    public event EventHandler<NgDayRequestEventArgs>? DayAnnotationRequested;

    public NgOverviewView()
    {
        InitializeComponent();
        // 同一窗口可放置多个浏览器，命名筛选组不能跨组件互相排斥。
        string group = "NgOverviewStatus_" + Guid.NewGuid().ToString("N");
        NgAllFilter.GroupName = NgPendingFilter.GroupName = NgDoneFilter.GroupName = group;
        Unloaded += (_, _) => { Model.CancelPendingQuery(); Model.CancelReconcile(); };
    }

    public void EnsureDefaultDates(DateTime today)
    {
        var range = NgProgressViewModel.GetDatePreset(6, today);
        if (EndText.Length == 0) NgEndDate.Text = range.End.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (StartText.Length == 0) NgStartDate.Text = range.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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
        NgStatisticsPanel.Visibility = Model.HasResult ? Visibility.Visible : Visibility.Collapsed;
        NgStatisticsPanel.ToolTip = $"{Model.StatisticsLabel}，全机台统计：绿色为已标注，琥珀色为未标注。工具栏及下方批次列表为当前机台。";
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
        if (IsEnabled) QueryRequested?.Invoke(this, EventArgs.Empty);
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
        NgStartDate.Text = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        NgEndDate.Text = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        QueryRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NgOverviewDate_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (IsEnabled) QueryRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NgOverviewFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (NgOverviewDays is not null && Model.HasResult && Visibility == Visibility.Visible) Render(keepScroll: false);
    }

    private void NgOverviewDate_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (NgTodayButton is null || NgLastWeekButton is null) return;
        bool validStart = NgProgressViewModel.TryDate(StartText, out var start);
        bool validEnd = NgProgressViewModel.TryDate(EndText, out var end);
        var today = DateTime.Today;
        var range = NgProgressViewModel.GetDatePreset(6, today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgTodayButton, validStart && validEnd && start == today && end == today);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgLastWeekButton, validStart && validEnd && start == range.Start && end == range.End);
        if (NgOverviewDays is not null && Visibility == Visibility.Visible) ResetResult("日期已更改，请点击查询");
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
