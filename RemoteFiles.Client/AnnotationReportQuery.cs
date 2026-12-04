using Transfer.Core.Remote;

namespace RemoteFiles.Client;

internal sealed class AnnotationReportQuery(RemoteFileClient client)
{
    internal const string Equipment616 = "616";

    public Task<RemoteAnnotation[]> LoadAsync(DateTime start, DateTime end, string deviceFilter,
        IProgress<int> progress, CancellationToken ct) =>
        client.GetAnnotationReportAsync(start, end, deviceFilter, progress, ct);

    public async Task<string[]> LoadCategoriesAsync(CancellationToken ct) =>
        (await client.GetAnnotationDictionaryAsync(ct)).Categories.Select(item => item.Name).ToArray();

    public async Task<RemoteAnnotationStatistics[]> LoadStatisticsAsync(DateTime start, DateTime end, CancellationToken ct)
    {
        int days = (end.Date - start.Date).Days + 1;
        var daily = new RemoteAnnotationStatistics[days][];
        await Parallel.ForEachAsync(Enumerable.Range(0, days),
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct },
            async (offset, token) => daily[offset] = await client.GetAnnotationStatisticsAsync(start.AddDays(offset), token));
        return daily.SelectMany(day => day)
            .GroupBy(item => item.EquipmentType, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RemoteAnnotationStatistics(group.Key,
                group.Sum(item => item.Annotated), group.Sum(item => item.Unannotated)))
            .ToArray();
    }

    internal static bool Is616(string? value)
    {
        string? name = value?.Trim();
        return name == Equipment616 || string.Equals(name, "DS616", StringComparison.OrdinalIgnoreCase);
    }
}
