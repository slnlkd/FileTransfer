using System.ComponentModel;
using System.IO;
using RemoteFiles.Desktop;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

/// <summary>报表状态由 UI 上下文串行驱动，不持有窗口或控件。</summary>
public sealed class AnnotationReportViewModel(IAnnotationReportQuery query, Func<DateTime>? today = null)
    : INotifyPropertyChanged, IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<DateTime> currentDate = today ?? (() => DateTime.Today);
    private CancellationTokenSource? active;
    private RemoteAnnotation[] results = [];
    private int pageSize = 50;
    private bool disposed;
    public event PropertyChangedEventHandler? PropertyChanged;
    public RemoteAnnotation[] PageRows { get; private set; } = [];
    public RemoteAnnotationStatistics[] Statistics { get; private set; } = [];
    public string[] TypeChoices { get; private set; } = [AnnotationReportQuery.Equipment616];
    public string[] OperatorChoices { get; private set; } = [];
    public string[] CategoryChoices { get; private set; } = [];
    public int TotalCount => results.Length;
    public int PageCount => (TotalCount + pageSize - 1) / pageSize;
    public int PageIndex { get; private set; }
    public bool IsLoading => active is not null;
    public bool CanCancel => active is { IsCancellationRequested: false };
    public string Status { get; private set; } = "";
    public string StatisticsStatus { get; private set; } = "统计暂未更新";
    public string StatisticsLabel { get; private set; } = "";
    public string SortMember { get; private set; } = nameof(RemoteAnnotation.UpdatedAt);
    public ListSortDirection SortDirection { get; private set; } = ListSortDirection.Descending;
    public int PageSize
    {
        get => pageSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (pageSize == value) return;
            pageSize = value;
            SetPage(0);
        }
    }

    public async Task RefreshAsync(AnnotationReportFilter filter)
    {
        if (disposed || IsLoading) return;
        if (filter.Start is not { } from || filter.End is not { } to || to.Date < from.Date || (to.Date - from.Date).Days >= 31)
        { SetStatus("请选择有效的对线日期，范围最多 31 天。"); return; }
        DateTime start = from.Date, end = to.Date;
        if (end > currentDate().Date) { SetStatus("对线结束日期不能晚于今天。"); return; }
        using var request = active = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = request.Token;
        Changed(nameof(IsLoading)); Changed(nameof(CanCancel));
        SetStatus("正在查询服务端标注记录…");
        var progress = new Progress<int>(received =>
        {
            if (!disposed && !token.IsCancellationRequested && ReferenceEquals(active, request))
                SetStatus($"正在读取标注记录 · 已接收 {received} 条");
        });
        var statisticsTask = ReadStatisticsAsync(start, end, token);
        try
        {
            var criteria = new RemoteAnnotationReportFilter(filter.Type, filter.Batch, filter.Person, filter.Category).Normalize();
            var rows = await query.LoadAsync(filter with { Start = start, End = end }, progress, token);
            if (!disposed && !token.IsCancellationRequested && !statisticsTask.IsCompleted)
                SetStatus("正在汇总所选日期的 NG 统计…");
            var (statistics, status) = await statisticsTask;
            token.ThrowIfCancellationRequested();
            if (disposed) return;
            TypeChoices = MergeChoices(TypeChoices, rows.Select(row => DisplayEquipmentType(row.EquipmentType)));
            OperatorChoices = MergeChoices(OperatorChoices, rows.Select(row => row.Operator));
            CategoryChoices = MergeChoices(CategoryChoices, rows.Select(row => row.CategoryName));
            Changed(nameof(TypeChoices)); Changed(nameof(OperatorChoices)); Changed(nameof(CategoryChoices));
            results = rows.Where(criteria.Matches)
                .Select(row => row with { EquipmentType = DisplayEquipmentType(row.EquipmentType), UpdatedAt = AnnotationContext.GetDisplayTime(row.UpdatedAt) })
                .OrderByDescending(row => row.UpdatedAt).ToArray();
            SortMember = nameof(RemoteAnnotation.UpdatedAt); SortDirection = ListSortDirection.Descending;
            Changed(nameof(SortMember));
            SetPage(0);
            Statistics = statistics;
            StatisticsStatus = status;
            StatisticsLabel = start == end ? $"{start:yyyy-MM-dd}" : $"{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}";
            Changed(nameof(Statistics)); Changed(nameof(StatisticsStatus)); Changed(nameof(StatisticsLabel));
            SetStatus(TotalCount == 0 ? "所选日期没有符合筛选条件的标注。" : $"共 {TotalCount} 条标注记录");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!disposed) SetStatus(TotalCount == 0 ? "查询已取消。" : $"查询已取消，当前显示上次的 {TotalCount} 条记录。");
        }
        catch (Exception ex) { if (!disposed) SetStatus("查询标注报表失败：" + ex.Message); }
        finally
        {
            if (!statisticsTask.IsCompleted) request.Cancel();
            await statisticsTask;
            if (ReferenceEquals(active, request)) active = null;
            if (!disposed) { Changed(nameof(IsLoading)); Changed(nameof(CanCancel)); }
        }
    }

    public async Task LoadCategoriesAsync()
    {
        if (disposed) return;
        var token = lifetime.Token;
        try
        {
            var categories = await query.LoadCategoriesAsync(token);
            if (disposed || token.IsCancellationRequested) return;
            CategoryChoices = MergeChoices(CategoryChoices, categories);
            Changed(nameof(CategoryChoices));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug(ex, "读取标注报表的异常分类失败"); }
    }

    private async Task<(RemoteAnnotationStatistics[] Rows, string Status)> ReadStatisticsAsync(DateTime start, DateTime end, CancellationToken token)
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
            return ([], ex is IOException && ex.Message is "请更新服务端以查看 NG 统计。" or "当前服务端未配置 Oracle NG 统计。"
                ? ex.Message : "统计加载失败，查询时可重试");
        }
    }

    public void Cancel()
    {
        if (!CanCancel) return;
        SetStatus("正在取消查询…");
        active!.Cancel();
        Changed(nameof(CanCancel));
    }

    public void SetPage(int index)
    {
        PageIndex = Math.Clamp(index, 0, Math.Max(0, PageCount - 1));
        PageRows = results.Skip(PageIndex * pageSize).Take(pageSize).ToArray();
        Changed(nameof(PageRows));
    }

    public void Sort(string member, ListSortDirection direction)
    {
        if (IsLoading || disposed) return;
        Func<RemoteAnnotation, object?> key = member switch
        {
            nameof(RemoteAnnotation.AutoLineDate) => row => row.AutoLineDate,
            nameof(RemoteAnnotation.EquipmentNo) => row => row.EquipmentNo,
            nameof(RemoteAnnotation.EquipmentType) => row => row.EquipmentType,
            nameof(RemoteAnnotation.BatchNumber) => row => row.BatchNumber,
            nameof(RemoteAnnotation.Operator) => row => row.Operator,
            nameof(RemoteAnnotation.UpdatedAt) => row => row.UpdatedAt,
            nameof(RemoteAnnotation.CategoryName) => row => row.CategoryName,
            nameof(RemoteAnnotation.PlanName) => row => row.PlanName,
            nameof(RemoteAnnotation.Note) => row => row.Note,
            _ => throw new ArgumentException("未知报表排序字段", nameof(member))
        };
        results = (direction == ListSortDirection.Ascending ? results.OrderBy(key) : results.OrderByDescending(key)).ToArray();
        SortMember = member; SortDirection = direction;
        Changed(nameof(SortMember)); SetPage(0);
    }

    private void SetStatus(string value) { Status = value; Changed(nameof(Status)); }
    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    private static string? DisplayEquipmentType(string? value) => AnnotationReportQuery.Is616(value) ? AnnotationReportQuery.Equipment616 : value;
    private static string[] MergeChoices(IEnumerable<string> known, IEnumerable<string?> values) =>
        known.Concat(values.OfType<string>()).Where(value => !string.IsNullOrWhiteSpace(value) && value != "全部")
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value).ToArray();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel(); lifetime.Dispose();
    }
}
