namespace Transfer.Core.Remote;

public sealed record RemoteAnnotationReportFilter(string EquipmentType = "", string Batch = "", string Person = "", string Category = "")
{
    public RemoteAnnotationReportFilter Normalize()
    {
        var value = new RemoteAnnotationReportFilter((EquipmentType ?? "").Trim(), (Batch ?? "").Trim(), (Person ?? "").Trim(), (Category ?? "").Trim());
        if (new[] { value.EquipmentType, value.Batch, value.Person, value.Category }.Any(text => text.Length > AnnotationStore.NameLimit))
            throw new IOException($"报表筛选不能超过 {AnnotationStore.NameLimit} 个字符。");
        return value;
    }
    public bool Matches(RemoteAnnotation row) => MatchesType(row, EquipmentType)
        && Contains(row.BatchNumber, Batch) && Contains(row.Operator, Person) && Contains(row.CategoryName, Category);
    private static bool Contains(string? text, string filter) => filter.Length == 0 || text?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;
    public static bool Is616(string? text) => text?.Trim() is "616" || string.Equals(text?.Trim(), "DS616", StringComparison.OrdinalIgnoreCase);
    private static bool MatchesType(RemoteAnnotation row, string type) => Is616(type)
        ? Is616(row.EquipmentType) || row.FolderPath?.Split(['/', '\\']).SkipLast(2).Any(Is616) == true : Contains(row.EquipmentType, type);
}

public interface IFilteredAnnotationReportRepository
{
    IAsyncEnumerable<RemoteAnnotation> ReadReportAsync(DateTime start, DateTime endExclusive, string equipmentFilter,
        RemoteAnnotationReportFilter filter, CancellationToken ct);
}

public interface IAnnotationStatisticsRangeRepository
{
    Task<RemoteAnnotationStatistics[]> ReadStatisticsAsync(DateTime start, DateTime endExclusive, CancellationToken ct);
}

internal static class AnnotationStatistics
{
    internal static async Task<RemoteAnnotationStatistics[]> ReadDaysAsync(DateTime start, DateTime endExclusive,
        Func<DateTime, CancellationToken, Task<RemoteAnnotationStatistics[]>> read, CancellationToken ct)
    {
        int days = (endExclusive - start).Days;
        var rows = new RemoteAnnotationStatistics[days][];
        await Parallel.ForEachAsync(Enumerable.Range(0, days),
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct },
            async (offset, token) => rows[offset] = await read(start.AddDays(offset), token).ConfigureAwait(false)).ConfigureAwait(false);
        return rows.SelectMany(day => day).GroupBy(row => row.EquipmentType, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RemoteAnnotationStatistics(group.Key, group.Sum(row => row.Annotated), group.Sum(row => row.Unannotated))
            {
                Machines = group.Any(row => row.Machines is null) ? null : group.SelectMany(row => row.Machines!)
                    .GroupBy(m => m.EquipmentNo, StringComparer.OrdinalIgnoreCase)
                    .Select(m => new RemoteMachineStatistics(m.Key, m.Sum(x => x.Annotated), m.Sum(x => x.Unannotated))).ToArray()
            }).ToArray();
    }
}
