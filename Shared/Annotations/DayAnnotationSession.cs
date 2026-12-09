using System.ComponentModel;
using System.IO;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

public sealed record AnnotationBatchData(RemoteEntry[] Images, AnnotationContext Context, int HistoryCount);
public sealed record AnnotationBatchWrite(string Folder, string ImageName, AnnotationWriteKind Kind, RemoteAnnotation? Saved);

/// <summary>UI 上下文串行调用的连续标注队列；日期参数可将队列限制为单日。</summary>
public sealed class DayAnnotationSession : INotifyPropertyChanged, IDisposable
{
    private readonly RemoteNgBatch[] batches;
    private readonly Func<RemoteNgBatch, CancellationToken, Task<AnnotationBatchData>> load;
    private readonly HashSet<string> completed = new(StringComparer.Ordinal);
    private readonly HashSet<string> skipped = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource lifetime = new();
    private int cursor = -1;
    private bool disposed;
    public DateTime? Date { get; }
    public int Total => batches.Length;
    public int Completed => completed.Count;
    public int Remaining => Total - Completed;
    public int Skipped => skipped.Count;
    public string Equipment { get; }
    public RemoteNgBatch? CurrentBatch { get; private set; }
    public AnnotationBatchData? CurrentData { get; private set; }
    public bool IsLoading { get; private set; }
    public bool IsFinished { get; private set; }
    public bool IsStopped { get; private set; }
    public bool CurrentPending => CurrentBatch is { } batch && !completed.Contains(batch.Path) && !skipped.Contains(batch.Path);
    public string Error { get; private set; } = "";
    public string Message { get; private set; } = "";
    public string LastSavedBatch { get; private set; } = "";
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<RemoteNgBatch>? BatchCompleted;

    public DayAnnotationSession(DateTime? date, IEnumerable<RemoteNgBatch> batches,
        Func<RemoteNgBatch, CancellationToken, Task<AnnotationBatchData>> load)
    {
        Date = date?.Date;
        this.batches = batches.GroupBy(batch => batch.Path, StringComparer.Ordinal).Select(group => group.First()).ToArray();
        Equipment = this.batches.Length == 0 ? "" : new AnnotationContext(this.batches[0].Path, this.batches[0].Path, []).EquipmentNo;
        this.load = load;
        foreach (var batch in this.batches)
        {
            var context = new AnnotationContext(batch.Path, batch.Path, []);
            if (context.BatchDate is not { } batchDate || (Date is { } day && batchDate.Date != day)
                || context.EquipmentNo != Equipment)
                throw new ArgumentException("连续标注批次必须属于同一机台和选定日期范围", nameof(batches));
            if (batch.Annotated) completed.Add(batch.Path);
        }
    }

    public async Task<bool> AdvanceAsync()
    {
        if (disposed || IsStopped || IsLoading || IsFinished || CurrentPending) return false;
        var token = lifetime.Token;
        IsLoading = true; Error = ""; Message = "正在准备下一批…";
        CurrentBatch = null; CurrentData = null;
        Changed();
        try
        {
            for (int index = cursor + 1; index < batches.Length; index++)
            {
                var batch = batches[index];
                token.ThrowIfCancellationRequested();
                if (completed.Contains(batch.Path) || skipped.Contains(batch.Path)) { cursor = index; continue; }
                var data = await load(batch, token);
                token.ThrowIfCancellationRequested();
                if (IsStopped || disposed) return false;
                if (data.Context.FolderPath != batch.Path) throw new IOException("加载结果与当前批次不一致");
                if (data.Context.HistoryReadError is { } historyError) throw new IOException(historyError);
                if (data.HistoryCount > 0)
                {
                    completed.Add(batch.Path); cursor = index;
                    BatchCompleted?.Invoke(batch);
                    continue;
                }
                if (data.Context.Target?.Error is { } targetError) throw new IOException(targetError);
                if (data.Images.Length == 0) throw new IOException($"批次 {batch.Name} 没有可标注图片，请重试或结束后处理");
                cursor = index; CurrentBatch = batch; CurrentData = data;
                Message = "已进入批次 " + batch.Name;
                return true;
            }
            IsFinished = true;
            string scope = Date.HasValue ? "当日" : "当前页面";
            Message = Remaining == 0 ? $"{scope} NG 批次已全部标注完成" : $"本轮已结束，跳过 {Skipped} 批，仍有 {Remaining} 批未标注";
            return false;
        }
        catch (Exception) when (token.IsCancellationRequested || IsStopped || disposed) { return false; }
        catch (Exception ex)
        {
            Error = ex.Message;
            Message = LastSavedBatch.Length > 0 ? $"批次 {LastSavedBatch} 已保存，下一批加载失败" : "批次加载失败";
            return false;
        }
        finally { IsLoading = false; Changed(); }
    }

    public bool MarkSubmitted(RemoteAnnotation saved)
    {
        if (IsStopped || disposed || IsLoading || CurrentBatch is not { } batch || saved.FolderPath != batch.Path
            || CurrentData is null || !CurrentData.Images.Any(image => image.Name == saved.ImageName)
            || !completed.Add(batch.Path)) return false;
        LastSavedBatch = batch.Name;
        Message = $"批次 {batch.Name} 已保存";
        BatchCompleted?.Invoke(batch);
        Changed();
        return true;
    }

    public bool SkipCurrent()
    {
        if (IsStopped || disposed || IsLoading || !CurrentPending) return false;
        skipped.Add(CurrentBatch!.Path);
        Changed();
        return true;
    }

    public void RefreshCurrent(AnnotationBatchData data)
    {
        if (IsStopped || disposed || CurrentBatch?.Path != data.Context.FolderPath) return;
        CurrentData = data;
        if (data.HistoryCount > 0) completed.Add(CurrentBatch.Path);
        else completed.Remove(CurrentBatch.Path);
        Changed();
    }

    public void Stop(string message)
    {
        if (IsStopped || disposed) return;
        IsStopped = true; Message = message; CurrentBatch = null; CurrentData = null;
        lifetime.Cancel();
        Changed();
    }
    private void Changed() => PropertyChanged?.Invoke(this, new(null));
    public void Dispose()
    {
        if (disposed) return;
        Stop("连续标注已结束");
        disposed = true;
        lifetime.Dispose();
    }
}
