using Transfer.Core.Remote;

namespace RemoteFiles.Client;

public interface IAnnotationReportQuery
{
    Task<RemoteAnnotation[]> LoadAsync(DateTime start, DateTime end, string deviceFilter, IProgress<int> progress, CancellationToken ct);
    Task<RemoteAnnotation[]> LoadAsync(AnnotationReportFilter filter, IProgress<int> progress, CancellationToken ct) =>
        LoadAsync(filter.Start!.Value, filter.End!.Value, filter.Device.Trim(), progress, ct);
    Task<string[]> LoadCategoriesAsync(CancellationToken ct);
    Task<RemoteAnnotationStatistics[]> LoadStatisticsAsync(DateTime start, DateTime end, CancellationToken ct);
}

public sealed record AnnotationReportFilter(DateTime? Start, DateTime? End,
    string Device = "", string Type = "", string Batch = "", string Person = "", string Category = "");
