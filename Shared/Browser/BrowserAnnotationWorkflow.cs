using System.Diagnostics;
using System.IO;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>同一浏览器连接中的标注加载、字典复用和列表状态回写。</summary>
internal sealed class BrowserAnnotationWorkflow(RemoteFileClient endpoint) : IDisposable
{
    private readonly AnnotationDictionaryCache dictionary = new(endpoint.GetAnnotationDictionaryAsync);
    private readonly Dictionary<string, object> pendingRevocations = new(StringComparer.Ordinal);
    private ListingStatus? listing;

    internal sealed record WriteResult(string Folder, string? ImageName, RemoteAnnotation? ImageAnnotation,
        RemoteAnnotation? BatchAnnotation, bool BatchHasAnnotations);
    private sealed record ListingStatus(string Path, bool ShowsImages, Dictionary<string, RemoteAnnotation>? Index, string? Error);

    public string? ListingError => listing?.Error;

    public void ResetListing() => listing = null;

    public async Task<bool> LoadListingAsync(string path, bool showsImages, Func<bool> isCurrent, CancellationToken ct)
    {
        try
        {
            var items = showsImages
                ? await endpoint.GetAnnotationHistoryAsync(path, ct)
                : await endpoint.ListAnnotationsAsync(path, ct);
            if (!isCurrent()) return false;
            string? Key(RemoteAnnotation item) => showsImages ? item.ImageName : BatchNames.Normalize(item.BatchNumber);
            var index = items.Where(item => !string.IsNullOrEmpty(Key(item)))
                .GroupBy(item => Key(item)!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            listing = new(path, showsImages, index, null);
        }
        catch (Exception ex)
        {
            if (!isCurrent()) return false;
            Log.Warning(ex, "读取标注状态失败；目录 {RemoteDirectory}", path);
            listing = new(path, showsImages, null, "读取标注状态失败：" + ex.Message);
        }
        return true;
    }

    public void ApplyListingRows(IEnumerable<RemoteEntry> rows)
    {
        bool showsImages = listing?.ShowsImages == true;
        foreach (var entry in rows)
        {
            if (listing is null || !(showsImages ? entry.IsImage : entry.IsDirectory))
            {
                entry.AnnotationStatus = entry.AnnotationTip = "";
                continue;
            }

            // 保留完整批次号，避免同后缀的旧目录共享标注状态。
            string key = showsImages ? entry.Name : BatchNames.Normalize(entry.Name);
            if (listing.Index is { } index && index.TryGetValue(key, out var annotation))
            {
                entry.AnnotationStatus = "已标注";
                entry.AnnotationTip = $"{annotation.CategoryName} / {annotation.PlanName}\n{annotation.Operator} · {AnnotationContext.GetDisplayTime(annotation.UpdatedAt):yyyy-MM-dd HH:mm}";
            }
            else
            {
                entry.AnnotationStatus = listing.Error is null ? "未标注" : "未知";
                entry.AnnotationTip = listing.Error ?? entry.AnnotationStatus;
            }
        }
    }

    public bool ApplyWriteToListing(WriteResult result, IEnumerable<RemoteEntry> rows, bool onlyExistingRecord = false)
    {
        if (listing is not { Index: { } index } current) return false;
        bool showsImages = current.ShowsImages;
        int separator = result.Folder.LastIndexOf('/');
        string parent = separator < 0 ? "" : result.Folder[..separator];
        if (current.Path != (showsImages ? result.Folder : parent)) return false;

        string? key = showsImages ? result.ImageName : BatchNames.Normalize(Path.GetFileName(result.Folder));
        if (string.IsNullOrEmpty(key)) return false;
        var annotation = showsImages ? result.ImageAnnotation : result.BatchAnnotation;
        if (onlyExistingRecord && (annotation is null || !index.TryGetValue(key, out var currentAnnotation)
            || !SameEditedRecord(currentAnnotation, annotation))) return false;
        if (annotation is not null) index[key] = annotation;
        else if (showsImages || !result.BatchHasAnnotations) index.Remove(key);
        else return false;

        ApplyListingRows(rows.Where(item => string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase)));
        return true;
    }

    private static bool SameEditedRecord(RemoteAnnotation current, RemoteAnnotation edited) =>
        current.AnnotationId is { } id ? id == edited.AnnotationId
            : current.UpdatedAt == edited.UpdatedAt
                && string.Equals(current.FolderPath, edited.FolderPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(current.ImageName, edited.ImageName, StringComparison.OrdinalIgnoreCase);

    public async Task<AnnotationBatchData> LoadAsync(DirectoryNavigationState navigation, string folder, bool fromNg,
        CancellationToken ct = default, bool fresh = false)
    {
        long started = Stopwatch.GetTimestamp();
        string displayPath = (navigation.RootName ?? "共享根目录") + "/" + folder;
        var listing = fresh ? ReadFreshDirectoryAsync(folder, ct) : navigation.GetUnfilteredAsync(folder, ct);
        var historyRead = ReadHistoryAsync(folder, ct);
        var targetRead = fromNg ? ReadTargetAsync(folder, ct) : Task.FromResult<RemoteAnnotationTarget?>(null);
        await Task.WhenAll(listing, historyRead, targetRead);
        ct.ThrowIfCancellationRequested();

        var (history, historyError) = await historyRead;
        var context = new AnnotationContext(folder, displayPath, history)
        {
            HistoryReadError = historyError,
            Target = await targetRead,
            OpenStartedAt = started,
            DictionaryCache = dictionary
        };
        return new((await listing).Where(entry => entry.IsImage).ToArray(), context, history.Length);
    }

    private async Task<RemoteEntry[]> ReadFreshDirectoryAsync(string folder, CancellationToken ct) =>
        (await endpoint.CallAsync(new("list", folder), ct)).Entries ?? [];

    private async Task<(RemoteAnnotation[] History, string? Error)> ReadHistoryAsync(string folder, CancellationToken ct = default)
    {
        try { return (await endpoint.GetAnnotationHistoryAsync(folder, ct), null); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Warning(ex, "读取对线标注失败；目录 {RemoteDirectory}", folder);
            return ([], "读取标注历史失败：" + ex.Message);
        }
    }

    private async Task<RemoteAnnotationTarget?> ReadTargetAsync(string folder, CancellationToken ct)
    {
        try { return await endpoint.GetAnnotationTargetAsync(folder, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Warning(ex, "定位 NG 结果失败；目录 {RemoteDirectory}", folder);
            return new(Error: "定位 NG 结果失败：" + ex.Message);
        }
    }

    public void InvalidateRevocations() => pendingRevocations.Clear();

    public WriteResult RecordSubmission(string folder, RemoteAnnotation saved)
    {
        pendingRevocations.Remove(folder);
        return new(folder, saved.ImageName, saved, saved, true);
    }

    public async Task<WriteResult?> ReadAfterRevokeAsync(string folder, string imageName)
    {
        object revision = new();
        pendingRevocations[folder] = revision;
        try
        {
            var (history, hasAnnotations) = await endpoint.GetAnnotationHistoryStateAsync(folder);
            if (pendingRevocations.GetValueOrDefault(folder) != revision) return null;
            var imageAnnotation = history.FirstOrDefault(item => string.Equals(item.ImageName, imageName, StringComparison.OrdinalIgnoreCase));
            return new(folder, imageName, imageAnnotation, history.FirstOrDefault(), hasAnnotations ?? history.Length > 0);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "撤销后读取批次标注失败；目录 {RemoteDirectory}", folder);
            return null;
        }
        finally
        {
            if (pendingRevocations.GetValueOrDefault(folder) == revision) pendingRevocations.Remove(folder);
        }
    }

    public void Dispose()
    {
        ResetListing();
        InvalidateRevocations();
        dictionary.Dispose();
    }
}
