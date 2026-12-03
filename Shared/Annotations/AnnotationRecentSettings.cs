using System.IO;
using System.Text;
using System.Text.Json;
using Serilog;
using Transfer.Core;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>记录最近选择的归类/方案，供标注下拉置顶。只保存本机客户端偏好。</summary>
internal static class AnnotationRecentSettings
{
    private const int Limit = 6;
    private const string FileName = "annotation-recent.json";
    private static readonly object gate = new();

    public static string[] Load(AnnotationDictionaryKind kind)
    {
        if (kind is not (AnnotationDictionaryKind.Category or AnnotationDictionaryKind.Plan)) return [];
        lock (gate)
        {
            try
            {
                var state = Read();
                return kind == AnnotationDictionaryKind.Category ? state.Categories ?? [] : state.Plans ?? [];
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "读取最近标注字典失败");
                return [];
            }
        }
    }

    public static void Remember(AnnotationDictionaryKind kind, string name)
    {
        if (kind is not (AnnotationDictionaryKind.Category or AnnotationDictionaryKind.Plan)
            || string.IsNullOrWhiteSpace(name)) return;
        lock (gate)
        {
            try
            {
                var state = Read();
                var items = (kind == AnnotationDictionaryKind.Category ? state.Categories ?? [] : state.Plans ?? [])
                    .Where(item => !string.Equals(item, name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                items.Insert(0, name);
                if (items.Count > Limit) items.RemoveRange(Limit, items.Count - Limit);
                if (kind == AnnotationDictionaryKind.Category) state.Categories = items.ToArray();
                else state.Plans = items.ToArray();
                Write(state);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "保存最近标注字典失败");
            }
        }
    }

    private static State Read()
    {
        string path = AppLogging.GetSettingsPath(FileName);
        if (!File.Exists(path)) return new();
        return JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new();
    }

    private static void Write(State state)
    {
        string path = AppLogging.GetSettingsPath(FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(state), new UTF8Encoding(false));
    }

    private sealed class State
    {
        public string[] Categories { get; set; } = [];
        public string[] Plans { get; set; } = [];
    }
}
