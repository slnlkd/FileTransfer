using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Transfer.Core.Remote;

public static class RemoteClientUpdatePublisher
{
    private const string ManifestName = "manifest.json";
    private const int ManifestLimit = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<string> PublishAsync(RemoteFileClient client, string target, string artifact,
        IProgress<string>? status = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!target.Split('/').Last().Equals("updates", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请先打开服务端的 updates 目录。");

        var staging = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $".client-release-{Guid.NewGuid():N}"));
        try
        {
            status?.Report("正在校验客户端更新包…");
            var (manifest, json, package) = await StagePackageAsync(artifact, staging.FullName, ct).ConfigureAwait(false);
            string manifestPath = $"{target}/{ManifestName}";
            var snapshot = await client.CallAsync(new("text", manifestPath), ct).ConfigureAwait(false);
            var current = ParseManifest(snapshot.Text);
            var active = await client.CheckUpdateAsync(ct).ConfigureAwait(false);
            if (active.Version != current.Version || active.FileName != current.File || !SameHash(active.Sha256, current.Sha256))
                throw new IOException("所选目录的清单与服务端当前分发的更新不一致，请检查 updates 目录或刷新后重试。");

            int order = Version.Parse(manifest.Version).CompareTo(Version.Parse(current.Version));
            if (order < 0 || (order == 0 && (current.File != manifest.File || !SameHash(current.Sha256, manifest.Sha256))))
                throw new IOException($"服务端已发布 {current.Version}，请使用更高的版本号。");
            if (order == 0) return manifest.Version;

            status?.Report($"正在上传客户端 {manifest.Version}…");
            string packagePath = $"{target}/{manifest.File}";
            try { await client.UploadAsync(package, packagePath, false, progress, ct).ConfigureAwait(false); }
            catch (IOException ex) when (ex.Message == "目标文件已存在，需要选择覆盖")
            {
                // A previous attempt may have uploaded the ZIP before switching the manifest.
                string existing = Path.Combine(staging.FullName, "remote.zip");
                await client.DownloadFileAsync(packagePath, existing, ct: ct).ConfigureAwait(false);
                if (!SameHash(await HashAsync(existing, ct).ConfigureAwait(false), manifest.Sha256))
                    throw new IOException("服务器已有同名 ZIP 且校验值不同，请使用更高的版本号。");
            }

            status?.Report("正在切换服务端更新清单…");
            await client.CallAsync(new("save", manifestPath, json, snapshot.Version, "65001:plain"), ct).ConfigureAwait(false);
            var published = await client.CheckUpdateAsync(ct).ConfigureAwait(false);
            if (published.Version != manifest.Version || published.FileName != manifest.File || !SameHash(published.Sha256, manifest.Sha256))
                throw new IOException("服务端当前分发的版本与本次发布不一致，请刷新确认。");
            return manifest.Version;
        }
        finally
        {
            try { staging.Delete(true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<(Manifest Manifest, string Json, string Package)> StagePackageAsync(
        string artifact, string staging, CancellationToken ct)
    {
        bool isArchive = Path.GetExtension(artifact).Equals(".zip", StringComparison.OrdinalIgnoreCase);
        using var archive = isArchive ? ZipFile.OpenRead(artifact) : null;
        await using var manifestStream = archive is null ? File.OpenRead(artifact) : OpenEntry(archive, ManifestName);
        using var manifestReader = new StreamReader(manifestStream);
        if (manifestStream is FileStream { Length: > ManifestLimit } || archive?.GetEntry(ManifestName)?.Length > ManifestLimit)
            throw new IOException("更新清单过大。");
        string json = await manifestReader.ReadToEndAsync(ct).ConfigureAwait(false);
        var manifest = ParseManifest(json);
        if (manifest.File != $"FileTransfer.Client-{manifest.Version}-win-x64.zip")
            throw new IOException("更新清单引用的客户端 ZIP 名称不正确。");
        string stagedPackage = Path.Combine(staging, manifest.File);
        await using var source = archive is null
            ? File.OpenRead(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(artifact))!, manifest.File))
            : OpenEntry(archive, manifest.File);
        await using (var output = File.Create(stagedPackage))
            await source.CopyToAsync(output, ct).ConfigureAwait(false);
        if (!SameHash(await HashAsync(stagedPackage, ct).ConfigureAwait(false), manifest.Sha256))
            throw new IOException("客户端 ZIP 的 SHA-256 与更新清单不一致。");
        return (manifest, json, stagedPackage);
    }

    private static Stream OpenEntry(ZipArchive archive, string name) => archive.GetEntry(name)?.Open()
        ?? throw new IOException($"产物缺少 {name}，请选择 GitHub 下载的客户端更新产物或解压后的 manifest.json。");

    private static Manifest ParseManifest(string? json)
    {
        Manifest? manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(json ?? "", JsonOptions); }
        catch (JsonException ex) { throw new IOException("更新清单格式无效。", ex); }
        if (manifest is null || !Version.TryParse(manifest.Version, out var version) || version.Build < 0 || version.Revision >= 0
            || version.ToString(3) != manifest.Version || string.IsNullOrWhiteSpace(manifest.File)
            || manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(char.IsAsciiHexDigit))
            throw new IOException("更新清单格式无效。");
        return manifest;
    }

    private static bool SameHash(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, ct).ConfigureAwait(false));
    }

    private sealed record Manifest(string Version, string File, string Sha256);
}
