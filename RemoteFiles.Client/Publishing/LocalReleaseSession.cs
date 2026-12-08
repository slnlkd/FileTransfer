using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace RemoteFiles.Client;

internal static class LocalReleaseSession
{
    private sealed record CurrentRelease(string Manifest, string ManifestHash);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static string StatePath(string repository) => Path.Combine(repository, "artifacts", "publish", "current-release.json");

    internal static async Task<string?> LoadAsync(string repository)
    {
        string statePath = StatePath(repository);
        if (File.Exists(statePath))
        {
            var state = JsonSerializer.Deserialize<CurrentRelease>(await File.ReadAllTextAsync(statePath), JsonOptions)
                ?? throw new IOException("当前发布版本记录无效。");
            string manifest = Path.GetFullPath(Path.Combine(repository, state.Manifest));
            string updates = Path.GetFullPath(Path.Combine(repository, "artifacts", "updates")) + Path.DirectorySeparatorChar;
            if (!manifest.StartsWith(updates, StringComparison.OrdinalIgnoreCase)
                || await HashAsync(manifest) != state.ManifestHash)
                throw new IOException("当前发布包的清单已变化或丢失，请恢复原发布包。");
            await ValidateAsync(manifest);
            return manifest;
        }

        // Adopt the latest existing local package when upgrading from the window-only workflow.
        string directory = Path.Combine(repository, "artifacts", "updates");
        if (!Directory.Exists(directory)) return null;
        var latest = Directory.GetDirectories(directory)
            .Select(path => new { Path = path, Version = Version.TryParse(Path.GetFileName(path), out var v) ? v : null })
            .Where(item => item.Version is not null && File.Exists(Path.Combine(item.Path, "manifest.json")))
            .OrderByDescending(item => item.Version).FirstOrDefault();
        if (latest is null) return null;
        string candidate = Path.Combine(latest.Path, "manifest.json");
        await SaveAsync(repository, candidate);
        return candidate;
    }

    internal static async Task SaveAsync(string repository, string manifest)
    {
        await ValidateAsync(manifest);
        var state = new CurrentRelease(Path.GetRelativePath(repository, manifest), await HashAsync(manifest));
        string path = StatePath(repository);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(state));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private static async Task ValidateAsync(string manifest)
    {
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(manifest));
        var item = json.RootElement;
        string? version = item.GetProperty("version").GetString();
        string? file = item.GetProperty("file").GetString();
        if (!Version.TryParse(version, out _) || file != $"FileTransfer.Client-{version}-win-x64.zip")
            throw new IOException("当前发布包清单无效。");
        string zip = Path.Combine(Path.GetDirectoryName(manifest)!, file);
        if (!string.Equals(await HashAsync(zip), item.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new IOException("当前发布包的校验值不一致，请恢复原更新包。");
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input));
    }
}
