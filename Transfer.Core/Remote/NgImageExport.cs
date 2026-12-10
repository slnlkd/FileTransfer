using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Transfer.Core.Remote;

public sealed record NgImageExportFilter(DateTime StartDate, DateTime EndDate,
    string EquipmentType = "", string EquipmentNo = "", string RecipeNo = "")
{
    public NgImageExportFilter Normalize()
    {
        if (EndDate.Date < StartDate.Date || EndDate.Date == DateTime.MaxValue.Date)
            throw new IOException("请选择有效的日期范围");
        return new(StartDate.Date, EndDate.Date, NgImageExportFiles.NormalizeEquipmentType(EquipmentType),
            (EquipmentNo ?? "").Trim(), (RecipeNo ?? "").Trim());
    }
}

public sealed record NgImageExportRow(DateTime Date, string EquipmentType, string EquipmentNo,
    string Batch, string RecipeNo, string ServerName)
{
    [JsonIgnore]
    public NgImageExportBatch BatchKey => new(Date, EquipmentType, EquipmentNo, Batch);
}

public sealed record NgImageExportBatch(DateTime Date, string EquipmentType, string EquipmentNo, string Batch);
public sealed record NgImageExportFile(string Name, string Path, string Magnification, string EquipmentType);
public sealed record NgImageExportManifest(bool DirectoryFound, NgImageExportFile[] Files, int SkippedMagnification);

internal static partial class NgImageExportFiles
{
    [GeneratedRegex(@"^\d{14}(?:\d{3})?[_-]AI", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AiName();

    public static string NormalizeEquipmentType(string? value)
    {
        string model = (value ?? "").Trim().ToUpperInvariant();
        return model == "DS616" ? "616" : model;
    }

    public static NgImageExportManifest Read(RemoteFileStore store, NgImageExportBatch batch, CancellationToken ct)
    {
        string model = NormalizeEquipmentType(batch.EquipmentType);
        ValidateSegment(model);
        ValidateSegment(batch.EquipmentNo);
        ValidateSegment(batch.Batch);
        string day = batch.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        (string Root, string Model)[] roots = model is "616" or "未知机型"
            ? [($"616/{batch.EquipmentNo}", "616"), ($"DS616/{batch.EquipmentNo}", "616"), (batch.EquipmentNo, model)]
            : [($"{model}/{batch.EquipmentNo}", model), (batch.EquipmentNo, model)];
        bool directoryFound = false;
        var files = new List<NgImageExportFile>();
        int skipped = 0;
        var folders = roots.SelectMany(root => new[]
        {
            (Path: $"{root.Root}/SaveImages/{day}/{batch.Batch}", root.Model),
            (Path: $"{root.Root}/{day}/{batch.Batch}", root.Model)
        });
        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(store.Resolve(folder.Path))) continue;
            directoryFound = true;
            foreach (var item in store.List(folder.Path, ct))
            {
                if (item.IsDirectory || !IsImage(item.Name) || !AiName().IsMatch(item.Name)) continue;
                string stem = Path.GetFileNameWithoutExtension(item.Name);
                if (stem.EndsWith("低倍", StringComparison.Ordinal))
                    files.Add(new(item.Name, item.Path, "低倍", folder.Model));
                else if (stem.EndsWith("高倍", StringComparison.Ordinal) || folder.Model == "616")
                    files.Add(new(item.Name, item.Path, "高倍", folder.Model));
                else
                    skipped++;
            }
        }
        return new(directoryFound, files.ToArray(), skipped);
    }

    private static bool IsImage(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".tif" or ".tiff";

    private static void ValidateSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(['/', '\\', ':']) >= 0
            || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.EndsWith('.') || value.EndsWith(' '))
            throw new IOException("机型、机台或批次包含无效的目录名称");
    }
}
