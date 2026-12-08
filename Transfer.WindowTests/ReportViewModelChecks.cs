extern alias RemoteClient;
using System.ComponentModel;
using Transfer.Core.Remote;
using ReportModel = RemoteClient::RemoteFiles.Client.AnnotationReportViewModel;
using ReportFilter = RemoteClient::RemoteFiles.Client.AnnotationReportFilter;
using ReportQuery = RemoteClient::RemoteFiles.Client.IAnnotationReportQuery;

internal static class ReportViewModelChecks
{
    private static readonly DateTime Today = new(2026, 12, 7);
    private static readonly ReportFilter Filter = new(Today.AddDays(-1), Today.AddDays(-1));

    public static async Task RunAsync()
    {
        var source = new FakeQuery { Rows = [Row("B", "DS616", 2), Row("A", "AR7000", 1), Row("C", "616", 3)] };
        using var model = new ReportModel(source, () => Today) { PageSize = 2 };
        await model.RefreshAsync(Filter);
        Check(model.TotalCount == 3 && model.PageCount == 2 && model.PageRows.Select(r => r.EquipmentNo).SequenceEqual(["C", "B"]), "默认倒序和分页");
        model.Sort(nameof(RemoteAnnotation.EquipmentNo), ListSortDirection.Ascending);
        Check(model.PageRows.Select(r => r.EquipmentNo).SequenceEqual(["A", "B"]), "排序应覆盖所有记录");
        model.SetPage(100);
        Check(model.PageIndex == 1 && model.PageRows.Single().EquipmentNo == "C", "末页边界");
        model.PageSize = 50;
        Check(model.PageIndex == 0 && model.PageRows.Length == 3, "修改分页大小复位页码");
        await model.RefreshAsync(Filter with { Type = "616" });
        Check(model.TotalCount == 2 && model.PageRows.All(r => r.EquipmentType == "616"), "616 历史名称兼容");
        int reads = source.Reads;
        await model.RefreshAsync(Filter with { End = Today.AddDays(1) });
        Check(source.Reads == reads && model.TotalCount == 2 && model.Status.Contains("今天"), "无效日期不查询且保留结果");

        var pending = new TaskCompletionSource<RemoteAnnotation[]>();
        source.Read = _ => pending.Task;
        var request = model.RefreshAsync(Filter);
        await model.RefreshAsync(Filter);
        Check(source.Reads == reads + 1 && model.IsLoading, "防止重复查询");
        model.Cancel();
        pending.SetResult([Row("迟到", "616", 9)]);
        await request;
        Check(model.TotalCount == 2 && !model.IsLoading && model.Status.Contains("取消"), "取消忽略迟到结果并保留上次数据");
        source.Read = _ => Task.FromException<RemoteAnnotation[]>(new InvalidOperationException("测试故障"));
        await model.RefreshAsync(Filter);
        Check(model.TotalCount == 2 && model.Status.Contains("测试故障"), "失败保留上次数据");
        source.Read = _ => Task.FromResult(source.Rows);
        source.FailStatistics = true;
        await model.RefreshAsync(Filter);
        Check(model.TotalCount == 3 && model.StatisticsStatus.Contains("失败"), "统计故障不阻止报表");

        var closing = new TaskCompletionSource<RemoteAnnotation[]>();
        source.Read = _ => closing.Task;
        var final = model.RefreshAsync(Filter);
        model.Dispose();
        closing.SetResult([Row("关窗迟到", "616", 10)]);
        await final;
        Check(model.PageRows.All(r => r.EquipmentNo != "关窗迟到"), "释放后不接收结果");
        Console.WriteLine("通过：无窗口报表日期、筛选、全量排序分页、取消、统计降级和关闭检查");
    }

    private static RemoteAnnotation Row(string equipment, string type, int minute) =>
        new((type.Contains("616") ? "DS616/" + equipment + "/SaveImages" : equipment) + "/20261206/181_3",
            equipment, type, Today.AddDays(-1), "181_3", "归类", "方案", "备注", "人员", Today.AddMinutes(minute));
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }

    private sealed class FakeQuery : ReportQuery
    {
        public RemoteAnnotation[] Rows = [];
        public Func<CancellationToken, Task<RemoteAnnotation[]>>? Read;
        public int Reads;
        public bool FailStatistics;
        public Task<RemoteAnnotation[]> LoadAsync(DateTime start, DateTime end, string deviceFilter, IProgress<int> progress, CancellationToken ct)
        { Reads++; return Read?.Invoke(ct) ?? Task.FromResult(Rows); }
        public Task<string[]> LoadCategoriesAsync(CancellationToken ct) => Task.FromResult(new[] { "归类" });
        public Task<RemoteAnnotationStatistics[]> LoadStatisticsAsync(DateTime start, DateTime end, CancellationToken ct) =>
            FailStatistics ? Task.FromException<RemoteAnnotationStatistics[]>(new InvalidOperationException("统计故障"))
                : Task.FromResult(new[] { new RemoteAnnotationStatistics("616", 2, 1) });
    }
}
