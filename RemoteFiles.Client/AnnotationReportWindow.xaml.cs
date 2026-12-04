using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using RemoteFiles.Desktop;
using Serilog;
using Transfer.Core.Remote;
using Transfer.Desktop;

namespace RemoteFiles.Client;

public partial class AnnotationReportWindow : Window
{
    private const string AllChoices = "全部";
    private readonly AnnotationReportQuery query;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? activeQuery;
    private ListCollectionView results = new(Array.Empty<RemoteAnnotation>());
    private (TextBox Text, object Row, object? PreviousRow)? textPress;
    private int pageIndex;
    private bool closed;

    public AnnotationReportWindow(RemoteFileClient client)
    {
        query = new(client);
        InitializeComponent();
        ReportGrid.PreviewMouseLeftButtonDown += (_, _) => textPress = null;
        ReportGrid.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(RestoreRowDuringTextPress), true);
        ReportGrid.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(CompleteTextPress), true);
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        ResetFilters();
        PageSize.ItemsSource = new[] { 20, 50, 100 };
        PageSize.SelectedItem = 50;
        Loaded += LoadOnce;
        Closed += (_, _) =>
        {
            closed = true;
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private async void LoadOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadOnce;
        await Task.WhenAll(RefreshAsync(), LoadCategoryChoicesAsync());
    }

    private async void Query_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        ResetFilters();
        await RefreshAsync();
    }

    private async Task<(RemoteAnnotationStatistics[] Rows, string Status)> LoadStatisticsAsync(
        DateTime start, DateTime end, CancellationToken token)
    {
        try
        {
            var rows = await query.LoadStatisticsAsync(start, end, token);
            return (rows, rows.Length == 0 ? "所选日期暂无 NG 批次" : "");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return ([], ""); }
        catch (Exception ex)
        {
            Log.Warning(ex, "加载机型标注统计失败；对线开始日期 {StartDate}，结束日期 {EndDate}", start, end);
            string status = ex is IOException && ex.Message is
                "请更新服务端以查看 NG 统计。" or "当前服务端未配置 Oracle NG 统计。"
                ? ex.Message : "统计加载失败，查询时可重试";
            return ([], status);
        }
    }

    private void ResetFilters()
    {
        var today = DateTime.Today;
        StartDate.DisplayDateEnd = EndDate.DisplayDateEnd = today;
        StartDate.SelectedDate = EndDate.SelectedDate = today.AddDays(-1);
        DeviceFilter.Clear();
        BatchFilter.Clear();
        TypeFilter.ItemsSource ??= new[] { AllChoices, AnnotationReportQuery.Equipment616 };
        foreach (var filter in new[] { TypeFilter, OperatorFilter, CategoryFilter })
        {
            filter.ItemsSource ??= new[] { AllChoices };
            filter.SelectedItem = AllChoices;
        }
    }

    private async Task RefreshAsync()
    {
        if (closed || activeQuery is not null) return;
        if (StartDate.SelectedDate is not { } start || EndDate.SelectedDate is not { } end
            || end < start || (end - start).Days >= 31)
        {
            ReportStatus.Text = "请选择有效的对线日期，范围最多 31 天。";
            return;
        }
        if (end > DateTime.Today)
        {
            ReportStatus.Text = "对线结束日期不能晚于今天。";
            return;
        }

        string device = DeviceFilter.Text.Trim();
        string type = ReadChoice(TypeFilter);
        string batch = BatchFilter.Text.Trim();
        string person = ReadChoice(OperatorFilter);
        string category = ReadChoice(CategoryFilter);
        using var request = activeQuery = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = request.Token;
        SetQueryLoading(true);
        ReportStatus.Text = "正在查询服务端标注记录…";
        var progress = new Progress<int>(received =>
        {
            if (closed || token.IsCancellationRequested || !ReferenceEquals(activeQuery, request)) return;
            ReportStatus.Text = $"正在读取标注记录 · 已接收 {received} 条";
        });
        var statisticsTask = LoadStatisticsAsync(start, end, token);
        try
        {
            var result = await query.LoadAsync(start, end, device, progress, token);
            if (!statisticsTask.IsCompleted) ReportStatus.Text = "正在汇总所选日期的 NG 统计…";
            var (statistics, statisticsStatus) = await statisticsTask;
            token.ThrowIfCancellationRequested();
            if (closed) return;
            AddChoices(TypeFilter, result.Select(row => DisplayEquipmentType(row.EquipmentType)));
            AddChoices(OperatorFilter, result.Select(row => row.Operator));
            AddChoices(CategoryFilter, result.Select(row => row.CategoryName));
            var matching = result.Where(row => MatchesType(row, type)
                    && Matches(row.BatchNumber, batch) && Matches(row.Operator, person) && Matches(row.CategoryName, category))
                .Select(row => row with
                {
                    EquipmentType = DisplayEquipmentType(row.EquipmentType),
                    UpdatedAt = AnnotationContext.GetDisplayTime(row.UpdatedAt)
                })
                .OrderByDescending(row => row.UpdatedAt)
                .ToArray();
            foreach (var column in ReportGrid.Columns) column.SortDirection = null;
            AnalysisDateColumn.SortDirection = ListSortDirection.Descending;
            results = new(matching);
            pageIndex = 0;
            RenderPage();
            StatisticsDate.Text = start == end ? $"{start:yyyy-MM-dd}" : $"{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}";
            EquipmentStatistics.ItemsSource = statistics;
            StatisticsStatus.Text = statisticsStatus;
            ReportStatus.Text = matching.Length == 0 ? "所选日期没有符合筛选条件的标注。" : $"共 {matching.Length} 条标注记录";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!closed) ReportStatus.Text = results.Count == 0 ? "查询已取消。" : $"查询已取消，当前显示上次的 {results.Count} 条记录。";
        }
        catch (Exception ex)
        {
            if (!closed) ReportStatus.Text = "查询标注报表失败：" + ex.Message;
        }
        finally
        {
            if (!statisticsTask.IsCompleted) request.Cancel();
            await statisticsTask;
            activeQuery = null;
            if (!closed)
            {
                if (EquipmentStatistics.ItemsSource is null) StatisticsStatus.Text = "统计暂未更新";
                SetQueryLoading(false);
            }
        }
    }

    private void SetQueryLoading(bool loading)
    {
        Filters.IsEnabled = Pager.IsEnabled = !loading;
        LoadProgress.Visibility = CancelQuery.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        LoadProgress.IsIndeterminate = loading;
        if (!loading) return;
        CancelQuery.IsEnabled = true;
        LoadProgress.Value = 0;
    }

    private void CancelQuery_Click(object sender, RoutedEventArgs e)
    {
        if (activeQuery is not { IsCancellationRequested: false } request) return;
        CancelQuery.IsEnabled = false;
        ReportStatus.Text = "正在取消查询…";
        request.Cancel();
    }

    private int RowsPerPage => PageSize.SelectedItem is int size ? size : 50;
    private int PageCount => (results.Count + RowsPerPage - 1) / RowsPerPage;

    private void ReportText_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox { DataContext: RemoteAnnotation row } text)
            textPress = (text, row, ReportGrid.SelectedItem);
    }

    private void RestoreRowDuringTextPress(object sender, MouseButtonEventArgs e)
    {
        // DataGrid selects the pressed cell's row before the mouse event bubbles back here.
        if (textPress is { } press && ReportGrid.SelectedItem != press.PreviousRow)
            ReportGrid.SelectedItem = press.PreviousRow;
    }

    private void CompleteTextPress(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || textPress is not { } press) return;
        textPress = null;
        if (press.Text.DataContext != press.Row || press.Text.SelectionLength != 0) return;
        ReportGrid.SelectedItem = press.Row;
        ReportGrid.Focus();
    }

    private void RenderPage()
    {
        textPress = null;
        int pageCount = PageCount;
        pageIndex = Math.Clamp(pageIndex, 0, Math.Max(0, pageCount - 1));
        var rows = results.Cast<RemoteAnnotation>().Skip(pageIndex * RowsPerPage).Take(RowsPerPage).ToArray();
        ReportGrid.ItemsSource = rows;
        if (rows.Length > 0) ReportGrid.ScrollIntoView(rows[0]);
        PageStatus.Text = $"{(pageCount == 0 ? 0 : pageIndex + 1)} / {pageCount}";
        FirstPageButton.IsEnabled = PreviousPageButton.IsEnabled = pageIndex > 0;
        NextPageButton.IsEnabled = LastPageButton.IsEnabled = pageIndex + 1 < pageCount;
    }

    private void ShowPage(int index)
    {
        pageIndex = index;
        RenderPage();
    }

    private void PageSize_Changed(object sender, SelectionChangedEventArgs e) => ShowPage(0);
    private void FirstPage_Click(object sender, RoutedEventArgs e) => ShowPage(0);
    private void PreviousPage_Click(object sender, RoutedEventArgs e) => ShowPage(pageIndex - 1);
    private void NextPage_Click(object sender, RoutedEventArgs e) => ShowPage(pageIndex + 1);
    private void LastPage_Click(object sender, RoutedEventArgs e) => ShowPage(PageCount - 1);

    private void ReportGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (activeQuery is not null || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var column in ReportGrid.Columns) column.SortDirection = null;
        e.Column.SortDirection = direction;
        using (results.DeferRefresh())
        {
            results.SortDescriptions.Clear();
            results.SortDescriptions.Add(new(e.Column.SortMemberPath, direction));
        }
        pageIndex = 0;
        RenderPage();
    }

    private async Task LoadCategoryChoicesAsync()
    {
        var token = lifetime.Token;
        try
        {
            var categories = await query.LoadCategoriesAsync(token);
            if (!closed) AddChoices(CategoryFilter, categories);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug(ex, "读取标注报表的异常分类失败"); }
    }

    private static bool Matches(string? value, string filter) =>
        filter.Length == 0 || value?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;

    private static string? DisplayEquipmentType(string? type) =>
        AnnotationReportQuery.Is616(type) ? AnnotationReportQuery.Equipment616 : type;

    private static bool MatchesType(RemoteAnnotation row, string filter) =>
        AnnotationReportQuery.Is616(filter)
            ? AnnotationReportQuery.Is616(row.EquipmentType)
                || row.FolderPath?.Split(['/', '\\']).SkipLast(2).Any(AnnotationReportQuery.Is616) == true
            : Matches(row.EquipmentType, filter);

    private static string ReadChoice(ComboBox filter) =>
        filter.SelectedItem is string text && text != AllChoices ? text.Trim() : "";

    private static void AddChoices(ComboBox filter, IEnumerable<string?> values)
    {
        string selected = filter.SelectedItem as string ?? AllChoices;
        var known = filter.Items.Cast<string>().Concat(values.OfType<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value) && value != AllChoices)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value);
        filter.ItemsSource = new[] { AllChoices }.Concat(known).ToArray();
        filter.SelectedItem = selected;
    }
}
