using System.Globalization;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>
/// 标注模式上下文，按图片名查找当前批次的历史记录，并提供机台/日期/批次摘要。
/// </summary>
public sealed class AnnotationContext
{
    private readonly Dictionary<string, RemoteAnnotation[]> byImage;

    public AnnotationContext(string folderPath, string displayPath, IEnumerable<RemoteAnnotation> history)
    {
        FolderPath = folderPath;
        DisplayPath = displayPath;
        byImage = history
            .Where(item => !string.IsNullOrEmpty(item.ImageName))
            .GroupBy(item => item.ImageName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);

        (EquipmentNo, BatchDate, BatchNumber) = ParseBatch(folderPath);
        BatchSummary = string.Join(" · ",
            new[]
            {
                EquipmentNo,
                BatchDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                BatchNumber.Length > 0 ? "批次 " + BatchNumber : ""
            }.Where(text => !string.IsNullOrWhiteSpace(text)));
    }

    public string FolderPath { get; }
    public string DisplayPath { get; }
    public string EquipmentNo { get; }
    public DateTime? BatchDate { get; }
    public string BatchNumber { get; }
    public string BatchSummary { get; }
    public bool HasAnnotations => byImage.Count > 0;
    public string? HistoryReadError { get; init; }
    public RemoteAnnotationTarget? Target { get; init; }
    internal long? OpenStartedAt { get; init; }
    internal AnnotationDictionaryCache? DictionaryCache { get; init; }
    public IReadOnlyList<RemoteAnnotation> GetImageHistory(string imageName) => byImage.GetValueOrDefault(imageName) ?? [];

    // Oracle DATE 保留数据库的本地钟面时间，只有明确标记为 UTC 的时间需要转换。
    public static DateTime? GetDisplayTime(DateTime? time) => time is { Kind: DateTimeKind.Utc } utc ? utc.ToLocalTime() : time;

    private static (string Equipment, DateTime? Date, string Batch) ParseBatch(string folderPath)
    {
        string[] parts = folderPath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return ("", null, "");

        string batch = parts[^1];
        DateTime? date = null;
        int dateIndex = -1;
        for (int index = 1; index < parts.Length - 1; index++)
        {
            if (!DateTime.TryParseExact(parts[index], "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed)) continue;
            date = parsed;
            dateIndex = index;
            break;
        }

        string equipment;
        if (dateIndex > 0)
        {
            int equipmentIndex = dateIndex - 1;
            if (parts[equipmentIndex].Equals("SaveImages", StringComparison.OrdinalIgnoreCase) && equipmentIndex > 0)
                equipmentIndex--;
            equipment = parts[equipmentIndex];
        }
        else
        {
            equipment = parts.FirstOrDefault(part => part.StartsWith("A6", StringComparison.OrdinalIgnoreCase))
                ?? parts[0];
        }
        return (equipment, date, batch);
    }
}
