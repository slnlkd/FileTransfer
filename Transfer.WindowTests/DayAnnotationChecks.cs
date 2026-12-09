extern alias RemoteClient;
using System.IO;
using Transfer.Core.Remote;
using Session = RemoteClient::RemoteFiles.Desktop.DayAnnotationSession;
using BatchData = RemoteClient::RemoteFiles.Desktop.AnnotationBatchData;
using Context = RemoteClient::RemoteFiles.Desktop.AnnotationContext;

internal static class DayAnnotationChecks
{
    public static async Task RunStateAsync()
    {
        var date = new DateTime(2026, 12, 5);
        RemoteNgBatch[] batches = [new("3", "A601/20261205/3", true), new("181_3", "A601/20261205/181_3", false), new("182_3", "A601/20261205/182_3", false)];
        BatchData Data(RemoteNgBatch batch, int history = 0) => new([new("key.png", batch.Path + "/key.png", false, 1, default, default)],
            new Context(batch.Path, batch.Path, []), history);
        var calls = new List<string>();
        bool failNext = true;
        using var session = new Session(date, batches, (batch, _) =>
        {
            calls.Add(batch.Path);
            if (batch.Name == "182_3" && failNext) { failNext = false; throw new IOException("下一批读取失败"); }
            return Task.FromResult(Data(batch));
        });
        Check(await session.AdvanceAsync() && session.CurrentBatch?.Name == "181_3" && session.Completed == 1, "按完整批次跳过已标注项");
        Check(!await session.AdvanceAsync() && calls.Count == 1, "当前批次未提交不能自动越过");
        Check(!session.MarkSubmitted(new("other/folder", ImageName: "key.png")), "旧批次提交回调不得完成当前批次");
        Check(session.MarkSubmitted(new(batches[1].Path, ImageName: "key.png")) && session.Completed == 2, "一张关键图提交即完成一批");
        Check(!session.MarkSubmitted(new(batches[1].Path, ImageName: "key.png")) && session.Completed == 2, "重复回调不能重复计数");
        Check(!await session.AdvanceAsync() && session.Error.Contains("下一批读取失败") && session.LastSavedBatch == "181_3", "下一批失败须保留上一批已保存事实");
        Check(await session.AdvanceAsync() && session.CurrentBatch?.Name == "182_3", "失败重试仍进入相同下一批");
        Check(session.SkipCurrent(), "允许跳过当前批次");
        Check(!await session.AdvanceAsync() && session.IsFinished && session.Completed == 2 && session.Remaining == 1 && session.Skipped == 1, "跳过不能计为完成，不跨日期继续");
        var gate = new TaskCompletionSource<BatchData>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        using var closed = new Session(date, [batches[1]], (_, ct) => { seen = ct; return gate.Task; });
        var waiting = closed.AdvanceAsync();
        Check(!await closed.AdvanceAsync(), "加载期间不允许重复推进");
        closed.Stop("连接已切换");
        gate.SetResult(Data(batches[1]));
        Check(!await waiting && seen.IsCancellationRequested && closed.CurrentData is null && closed.IsStopped, "停止后拒绝迟到结果");
        using var observed = new Session(date, [batches[1]], (batch, _) => Task.FromResult(Data(batch, 1)));
        Check(!await observed.AdvanceAsync() && observed.IsFinished && observed.Completed == 1, "进入前发现已被标注则跳过");
        Console.WriteLine("通过：当日连续标注队列、完整批次、关键图完成、去重、跳过、失败重试与停止隔离");
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
