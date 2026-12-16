namespace RemoteFiles.Desktop;

/// <summary>仅在同一批次的 UI 上下文使用。大图与缩略图共享只读字节，取消最后一个等待者才中止读取。</summary>
public sealed class ImageReadCache : IDisposable
{
    private readonly Func<string, CancellationToken, Task<byte[]>> read;
    private readonly int limit;
    private readonly Dictionary<string, Pending> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> order = new();
    private long size;
    private bool disposed;

    private sealed class Pending
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<byte[]> Task = null!;
        public int Waiters;
    }

    public ImageReadCache(Func<string, CancellationToken, Task<byte[]>> read, int limit = 12 * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        this.read = read;
        this.limit = limit;
    }

    public async Task<byte[]> ReadAsync(string path, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (recent.TryGetValue(path, out var bytes)) return bytes;
        if (!pending.TryGetValue(path, out var work))
        {
            work = new Pending();
            pending.Add(path, work);
            work.Task = FetchAsync(path, work);
        }
        work.Waiters++;
        try
        {
            var result = await work.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (disposed) throw new OperationCanceledException();
            return result;
        }
        finally
        {
            if (--work.Waiters == 0 && !work.Task.IsCompleted)
            {
                pending.Remove(path);
                work.Stop.Cancel();
            }
        }
    }

    private async Task<byte[]> FetchAsync(string path, Pending work)
    {
        var token = work.Stop.Token;
        try
        {
            var bytes = await read(path, token);
            token.ThrowIfCancellationRequested();
            // 保留邻近缩略图刚刚读取的原文件，避免其后显示大图时再次下载。
            if (bytes.Length <= limit)
            {
                while (order.Count >= 32 || size + bytes.Length > limit)
                {
                    recent.Remove(order.Dequeue(), out var old);
                    size -= old!.Length;
                }
                recent.Add(path, bytes);
                order.Enqueue(path);
                size += bytes.Length;
            }
            return bytes;
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        finally
        {
            if (pending.TryGetValue(path, out var current) && current == work) pending.Remove(path);
            work.Stop.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var work in pending.Values.ToArray()) work.Stop.Cancel();
        recent.Clear();
        order.Clear();
        size = 0;
    }
}
