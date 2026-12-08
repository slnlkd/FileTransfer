using Transfer.Core.Remote;

namespace RemoteFiles.Client;

internal sealed class AnnotationReportQuery(RemoteFileClient client) : IAnnotationReportQuery
{
    internal const string Equipment616 = "616";

    public Task<RemoteAnnotation[]> LoadAsync(DateTime start, DateTime end, string deviceFilter,
        IProgress<int> progress, CancellationToken ct) =>
        client.GetAnnotationReportAsync(start, end, deviceFilter, progress, ct);

    public Task<RemoteAnnotation[]> LoadAsync(AnnotationReportFilter filter, IProgress<int> progress, CancellationToken ct) =>
        client.GetAnnotationReportAsync(filter.Start!.Value, filter.End!.Value, filter.Device.Trim(), progress, ct,
            new RemoteAnnotationReportFilter(filter.Type, filter.Batch, filter.Person, filter.Category));

    public async Task<string[]> LoadCategoriesAsync(CancellationToken ct) =>
        (await client.GetAnnotationDictionaryAsync(ct)).Categories.Select(item => item.Name).ToArray();

    public Task<RemoteAnnotationStatistics[]> LoadStatisticsAsync(DateTime start, DateTime end, CancellationToken ct) =>
        client.GetAnnotationStatisticsAsync(start, end, ct);

    internal static bool Is616(string? value)
    {
        return RemoteAnnotationReportFilter.Is616(value);
    }
}
