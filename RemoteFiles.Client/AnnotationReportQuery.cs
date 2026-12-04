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

    internal static bool Is616(string? value)
    {
        string? name = value?.Trim();
        return name == Equipment616 || string.Equals(name, "DS616", StringComparison.OrdinalIgnoreCase);
    }
}
