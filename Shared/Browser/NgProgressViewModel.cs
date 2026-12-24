using System.Collections.ObjectModel;
using System.Globalization;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

public enum NgProgressFilter { All, Pending, Annotated }

/// <summary>NG 进度的数据、查询和筛选状态；不依赖 WPF 控件。</summary>
public sealed class NgProgressViewModel : IDisposable
{
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy.MM.dd", "yyyyMMdd"];
    private readonly Dictionary<DateTime, bool> expanded = [];
    private CancellationTokenSource? active;
    private CancellationTokenSource? reconcile;
    private Func<CancellationToken, Task>? pendingReconcile;
    private int version;
    private NgProgressFilter filter;
    public string? Path { get; private set; }
    public RemoteNgDay[] Days { get; private set; } = [];
    public ObservableCollection<NgDayRow> Rows { get; } = [];
    public bool HasResult { get; private set; }
    public string Message { get; private set; } = "";
    public RemoteAnnotationStatistics[] Statistics { get; private set; } = [];
    public string StatisticsLabel { get; private set; } = "";
    public string StatisticsStatus { get; private set; } = "";
    private readonly Dictionary<string, bool> machines = new(StringComparer.OrdinalIgnoreCase);
    internal event Action? MachineStatusChanged;
    private string? CurrentMachine => Path?.Split('/').LastOrDefault(part => part.StartsWith("A6", StringComparison.OrdinalIgnoreCase));
    private bool allPendingKnown;
    public bool? MachineCompleted(string name) => machines.TryGetValue(name, out bool done) ? done : allPendingKnown ? true : null;

    private static bool HasPendingDetails(RemoteAnnotationStatistics[] rows) =>
        rows.All(row => row.Unannotated == (row.Machines?.Sum(machine => machine.Unannotated) ?? 0));

    private void UpdateMachines(bool statisticsAvailable = false, string[]? pendingMachines = null)
    {
        machines.Clear();
        allPendingKnown = pendingMachines is not null || (statisticsAvailable && HasPendingDetails(Statistics));
        if (pendingMachines is not null)
        {
            foreach (string machine in pendingMachines) machines[machine] = false;
        }
        else
        {
            foreach (var row in Statistics.SelectMany(type => type.Machines ?? []))
            {
                string name = row.EquipmentNo.Trim();
                machines[name] = row.Unannotated == 0 && MachineCompleted(name) != false;
            }
        }
        if (!allPendingKnown && CurrentMachine is { } current && HasResult)
            machines.TryAdd(current, Pending == 0);
        MachineStatusChanged?.Invoke();
    }

    public int Total => Days.Sum(day => day.Batches.Length);
    public int Annotated => Days.Sum(day => day.Batches.Count(batch => batch.Annotated));
    public int Pending => Total - Annotated;

    public static bool TryDate(string text, out DateTime date) => DateTime.TryParseExact(text.Trim(), DateFormats,
        CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    public static (DateTime Start, DateTime End) GetDatePreset(int daysBack, DateTime today)
    {
        var end = today.Date.AddDays(-1);
        return (end.AddDays(-daysBack), end);
    }
    public void SetPath(string? path)
    {
        if (Path == path) return;
        Invalidate(""); expanded.Clear(); Path = path;
    }
    public void Reset() { Invalidate(""); expanded.Clear(); Path = null; }
    public void Invalidate(string message)
    {
        CancelReconcile();
        version++; active?.Cancel();
        Clear(message);
    }
    private void Clear(string message)
    {
        foreach (var row in Rows) expanded[row.Date] = row.IsExpanded;
        HasResult = false; Days = []; Rows.Clear(); Message = message;
        Statistics = []; StatisticsLabel = ""; StatisticsStatus = "";
        UpdateMachines();
    }
    public void SetFilter(NgProgressFilter value)
    {
        filter = value;
        if (HasResult) Render();
    }
    public void RememberExpanded(DateTime date, bool value) => expanded[date] = value;
    public void SetBatchAnnotated(string folder, bool annotated)
    {
        for (int dayIndex = 0; dayIndex < Days.Length; dayIndex++)
        {
            var day = Days[dayIndex];
            int index = Array.FindIndex(day.Batches, batch => batch.Path == folder);
            if (index < 0) continue;
            if (day.Batches[index].Annotated == annotated) return;
            var batches = (RemoteNgBatch[])day.Batches.Clone();
            batches[index] = batches[index] with { Annotated = annotated };
            Days[dayIndex] = day with { Batches = batches };
            // 先按本机台批次更新，随后由后台统计核对。
            if (CurrentMachine is { } name)
            {
                machines[name] = Pending == 0;
                MachineStatusChanged?.Invoke();
            }
            Render();
            return;
        }
    }

    public void InvalidateQueryResponse() => version++;

    public void CancelPendingQuery()
    {
        version++;
        active?.Cancel();
    }

    public void QueueReconcile(Func<CancellationToken, Task> refresh)
    {
        pendingReconcile = refresh;
        if (reconcile is null) _ = RunReconcileAsync();
    }

    public void CancelReconcile()
    {
        pendingReconcile = null;
        reconcile?.Cancel();
        reconcile = null;
    }

    private async Task RunReconcileAsync()
    {
        using var source = reconcile = new CancellationTokenSource();
        try
        {
            while (pendingReconcile is not null)
            {
                await Task.Delay(150, source.Token);
                if (pendingReconcile is not { } refresh) break;
                pendingReconcile = null;
                await refresh(source.Token);
                source.Token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug(ex, "后台校准 NG 总览失败"); }
        finally
        {
            if (ReferenceEquals(reconcile, source)) reconcile = null;
        }
    }
    public RemoteNgBatch? FindNext(string completedFolder)
    {
        var batches = Days.SelectMany(day => day.Batches).ToArray();
        int index = Array.FindIndex(batches, batch => batch.Path == completedFolder);
        return batches.Skip(index + 1).Concat(batches.Take(index + 1)).FirstOrDefault(batch => !batch.Annotated);
    }

    public async Task<bool> QueryAsync(string startText, string endText,
        Func<string, DateTime, DateTime, CancellationToken, Task<RemoteNgDay[]>> query,
        CancellationToken ct = default, Func<bool>? isCurrent = null, bool preserveResultOnFailure = false,
        Func<DateTime, DateTime, CancellationToken, Task<RemoteAnnotationStatistics[]>>? statisticsQuery = null,
        Func<DateTime, DateTime, CancellationToken, Task<string[]>>? pendingMachineQuery = null)
    {
        if (Path is not { } path) return false;
        if (!TryDate(startText, out var start) || !TryDate(endText, out var end)
            || end < start || (end - start).TotalDays >= 31)
        {
            Invalidate("请输入有效日期，格式为 yyyy-MM-dd，范围最多 31 天");
            return false;
        }
        active?.Cancel();
        var cancel = active = CancellationTokenSource.CreateLinkedTokenSource(ct);
        int requested = ++version;
        string range = $"{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}";
        if ((allPendingKnown || machines.Count > 0) && StatisticsLabel != range)
        {
            allPendingKnown = false;
            machines.Clear();
            MachineStatusChanged?.Invoke();
        }
        bool Current() => requested == version && Path == path && (isCurrent?.Invoke() ?? true);
        try
        {
            var batchesTask = query(path, start, end, cancel.Token);
            var statisticsTask = ReadStatisticsAsync(start, end, statisticsQuery, cancel.Token);
            await Task.WhenAll(batchesTask, statisticsTask);
            var result = await batchesTask;
            ct.ThrowIfCancellationRequested();
            if (!Current() || cancel.IsCancellationRequested) return false;
            var statistics = await statisticsTask;
            string[]? pendingMachines = null;
            string status = statistics.Status;
            if (statistics.Available && !HasPendingDetails(statistics.Rows))
            {
                if (pendingMachineQuery is null)
                    status = "服务端未返回完整的机台明细，请更新服务端以查看所有机台状态。";
                else
                {
                    try { pendingMachines = await pendingMachineQuery(start, end, cancel.Token); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.Warning(ex, "读取机台待标注批次失败");
                        status = "机台状态查询失败，请刷新重试。";
                    }
                }
                ct.ThrowIfCancellationRequested();
                if (!Current() || cancel.IsCancellationRequested) return false;
            }
            Statistics = statistics.Rows; StatisticsStatus = status;
            StatisticsLabel = range;
            Days = result; HasResult = true; Render();
            UpdateMachines(statistics.Available, pendingMachines);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && cancel.IsCancellationRequested) { return false; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (Current())
            {
                if (!preserveResultOnFailure) Clear("读取标注批次失败：" + ex.Message);
                Log.Warning(ex, "读取 NG 总览失败；目录 {RemoteDirectory}", path);
            }
            return false;
        }
        finally
        {
            if (ReferenceEquals(active, cancel)) active = null;
            cancel.Dispose();
        }
    }

    private static async Task<(RemoteAnnotationStatistics[] Rows, string Status, bool Available)> ReadStatisticsAsync(
        DateTime start, DateTime end,
        Func<DateTime, DateTime, CancellationToken, Task<RemoteAnnotationStatistics[]>>? query, CancellationToken ct)
    {
        if (query is null) return ([], "", false);
        try
        {
            var rows = await query(start, end, ct);
            return (rows, rows.Length == 0 ? "所选日期暂无 NG 统计" : "", true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Warning(ex, "读取 NG 总览日期范围统计失败");
            string status = ex is System.IO.IOException && ex.Message is
                "请更新服务端以查看 NG 统计。" or "当前服务端未配置 Oracle NG 统计。"
                ? ex.Message : "统计加载失败，查询可重试";
            return ([], status, false);
        }
    }

    private void Render()
    {
        var previous = Rows.ToDictionary(day => day.Date);
        foreach (var day in Rows) expanded[day.Date] = day.IsExpanded;
        var next = new List<NgDayRow>();
        foreach (var day in Days)
        {
            var batches = filter == NgProgressFilter.All ? day.Batches
                : day.Batches.Where(batch => batch.Annotated == (filter == NgProgressFilter.Annotated)).ToArray();
            if (batches.Length == 0) continue;
            if (previous.TryGetValue(day.Date, out var row)) row.Update(day, batches);
            else row = new(day, batches, expanded.GetValueOrDefault(day.Date,
                day.Batches.Any(batch => !batch.Annotated)));
            next.Add(row);
        }
        for (int index = 0; index < next.Count; index++)
        {
            var row = next[index];
            if (index >= Rows.Count) Rows.Add(row);
            else if (!ReferenceEquals(Rows[index], row))
            {
                int existing = Rows.IndexOf(row);
                if (existing < 0) Rows.Insert(index, row);
                else Rows.Move(existing, index);
            }
        }
        while (Rows.Count > next.Count) Rows.RemoveAt(Rows.Count - 1);
        Message = Rows.Count > 0 ? "" : Days.Length == 0 ? "所选日期范围内没有可查看的 NG 批次" : "没有符合筛选条件的 NG 批次";
    }
    public void Dispose() { Reset(); }
}
