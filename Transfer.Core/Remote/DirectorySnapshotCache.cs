namespace Transfer.Core.Remote;

/// <summary>分页后续请求的短时快照；加载在锁外执行，失败或过大的目录不缓存。</summary>
internal sealed class DirectorySnapshotCache
{
    private sealed record Snapshot(RemoteEntry[] Rows, DateTime Stamp, DateTime Created)
    { internal DateTime Used { get; set; } = Created; }
    private readonly object gate = new();
    private readonly Dictionary<string, Snapshot> snapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, CancellationToken, RemoteEntry[]> load;
    private readonly Func<string, DateTime> stamp;
    private readonly Func<DateTime> now;
    private readonly int maxEntries, maxDirectories;
    private int totalEntries, generation;
    internal DirectorySnapshotCache(Func<string, CancellationToken, RemoteEntry[]> load, Func<string, DateTime> stamp,
        Func<DateTime>? utcNow = null, int maxEntries = 100_000, int maxDirectories = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDirectories);
        this.load = load; this.stamp = stamp; now = utcNow ?? (() => DateTime.UtcNow);
        this.maxEntries = maxEntries; this.maxDirectories = maxDirectories;
    }

    internal RemoteEntry[] Get(string path, bool allowCached, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        DateTime modified = stamp(path), at = now();
        RemoteEntry[]? cached = null;
        int version;
        lock (gate)
        {
            version = generation;
            if (snapshots.TryGetValue(path, out var hit))
            {
                var age = at - hit.Created;
                if (allowCached && hit.Stamp == modified && age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(10))
                { hit.Used = at; cached = hit.Rows; }
                else Remove(path);
            }
        }
        if (cached is not null) return Copy(cached, ct);
        var rows = load(path, ct);
        ct.ThrowIfCancellationRequested();
        if (rows.Length <= maxEntries && stamp(path) == modified)
        {
            lock (gate)
            {
                if (generation == version)
                {
                    Remove(path);
                    while (snapshots.Count >= maxDirectories || totalEntries + rows.Length > maxEntries)
                        Remove(snapshots.MinBy(pair => pair.Value.Used).Key);
                    snapshots[path] = new(rows, modified, at);
                    totalEntries += rows.Length;
                }
            }
        }
        return Copy(rows, ct);
    }

    private void Remove(string path)
    { if (snapshots.Remove(path, out var previous)) totalEntries -= previous.Rows.Length; }
    private static RemoteEntry[] Copy(RemoteEntry[] rows, CancellationToken ct) => rows.Select(row =>
    { ct.ThrowIfCancellationRequested(); return row with { }; }).ToArray();
    internal void Invalidate()
    { lock (gate) { generation++; snapshots.Clear(); totalEntries = 0; } }
}
