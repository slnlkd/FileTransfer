using RemoteFiles.Desktop;
using RemoteFiles.Client;
using Transfer.Core.Remote;

internal static class NgOverviewStateChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        using var state = new NgProgressViewModel();
        state.SetPath("machine");
        RemoteNgDay[] days = [new(new(2026, 12, 9), [new("181_1", "machine/09/181_1", true)]),
            new(new(2026, 12, 8), [new("182_1", "machine/08/182_1", false)])];
        Task<RemoteNgDay[]> Batches(string path, DateTime start, DateTime end, CancellationToken ct) => Task.FromResult(days);
        Task<RemoteAnnotationStatistics[]> Statistics(DateTime start, DateTime end, CancellationToken ct)
        {
            check(start == new DateTime(2026, 12, 8) && end == new DateTime(2026, 12, 9), "总览统计使用实际查询日期范围");
            return Task.FromResult<RemoteAnnotationStatistics[]>([new("616", 12, 3)]);
        }
        await state.QueryAsync("2026-12-08", "2026-12-09", Batches, statisticsQuery: Statistics);
        check(!state.Rows[0].IsExpanded && state.Rows[1].IsExpanded, "首次折叠完成日期并展开首个待标注日期");
        check(state.Statistics.Single().Annotated == 12 && state.Total == 2, "全机型统计独立于当前机台批次计数");
        state.Rows[0].IsExpanded = true;
        state.Rows[1].IsExpanded = false;
        await state.QueryAsync("2026-12-08", "2026-12-09", Batches, statisticsQuery: Statistics);
        check(state.Rows[0].IsExpanded && !state.Rows[1].IsExpanded, "重新查询保留用户展开和折叠选择");
        state.SetFilter(NgProgressFilter.Pending);
        check(state.Statistics.Single().Annotated == 12 && state.Rows.Count == 1, "批次状态筛选不改变全机型统计口径");
        await state.QueryAsync("2026-12-08", "2026-12-09", Batches,
            statisticsQuery: (_, _, _) => throw new IOException("数据库暂不可用"));
        check(state.HasResult && state.Total == 2 && state.Statistics.Length == 0 && state.StatisticsStatus.Contains("失败"),
            "统计失败保留批次查询并清除失效统计");
        var delayed = new TaskCompletionSource<RemoteAnnotationStatistics[]>();
        var old = state.QueryAsync("2026-12-08", "2026-12-09", Batches, statisticsQuery: (_, _, _) => delayed.Task);
        state.SetPath("another-machine");
        await state.QueryAsync("2026-12-08", "2026-12-09", (_, _, _, _) => Task.FromResult(Array.Empty<RemoteNgDay>()));
        delayed.SetResult([new("616", 99, 99)]);
        await old;
        check(state.Path == "another-machine" && state.Total == 0 && state.Statistics.Length == 0, "切换机台拒绝迟到统计与批次响应");
        await state.QueryAsync("2026-12-08", "2026-12-09", Batches, statisticsQuery: Statistics);
        state.InvalidateQueryResponse();
        state.SetBatchAnnotated("machine/08/182_1", true);
        days = days.Select(day => day with { Batches = day.Batches.Select(batch => batch with { Annotated = true }).ToArray() }).ToArray();
        var reconciled = new TaskCompletionSource();
        state.QueueReconcile(async ct =>
        {
            await state.QueryAsync("2026-12-08", "2026-12-09", Batches, ct, preserveResultOnFailure: true,
                statisticsQuery: (_, _, _) => Task.FromResult<RemoteAnnotationStatistics[]>([new("616", 13, 2)]));
            reconciled.SetResult();
        });
        await reconciled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        check(state.Pending == 0 && state.Statistics.Single() == new RemoteAnnotationStatistics("616", 13, 2),
            "连续标注写回后的后台校准同时刷新批次和全机型统计");
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<RemoteAnnotationStatistics[]>();
        var cancelled = state.QueryAsync("2026-12-08", "2026-12-09", Batches, cancel.Token,
            statisticsQuery: (_, _, ct) => pending.Task.WaitAsync(ct));
        cancel.Cancel();
        bool observed = false;
        try { await cancelled; } catch (OperationCanceledException) { observed = true; }
        check(observed && state.Statistics.Single().Annotated == 13 && state.Total == 2, "取消统计不覆盖已有查询结果");

        var lines = ReleaseNotesFormatting.Parse("重点更新\n- **NG 统计**：显示日期范围结果。\n- 保留原有标注，新增连续操作。\n未闭合 **符号").ToArray();
        check(lines[0][0].Bold && lines[1].Any(part => part.Bold && part.Text == "NG 统计"), "发布说明标题与显式重点加粗");
        check(string.Concat(lines[2].Select(part => part.Text)) == "- 保留原有标注，新增连续操作。"
            && string.Concat(lines[3].Select(part => part.Text)) == "未闭合 **符号", "历史说明强调不丢失内容且保留未闭合标记");
    }
}
