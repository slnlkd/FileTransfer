using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RemoteFiles.Client;

/// <summary>使用版本草稿、实际提交和界面差异生成说明，不从文件名推测修复效果。</summary>
internal static class ReleaseNotesGenerator
{
    private const string DraftHint = "无法可靠归纳尚未说明的代码改动。请在 Local/release-notes.txt 中填写首行为“适用版本: 本次版本号”的发布说明草稿。";
    private sealed record Change(string State, string Path, string[] Paths);

    internal static async Task<string> GenerateAsync(string repository, string version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string draft = Path.Combine(repository, "Local", "release-notes.txt");
        string draftVersion = "未指定";
        if (File.Exists(draft))
        {
            string[] parts = (await File.ReadAllTextAsync(draft, ct)).Trim().Split('\n', 2);
            const string versionPrefix = "适用版本:";
            if (parts[0].StartsWith(versionPrefix, StringComparison.Ordinal))
                draftVersion = parts[0][versionPrefix.Length..].Trim();
            if (parts.Length == 2 && parts[0].Trim() == $"适用版本: {version}" && parts[1].Trim().Length > 0)
                return $"客户端 {version}\n\n{parts[1].Trim()}";
        }
        try { return await GenerateFromGitAsync(repository, version, ct); }
        catch (IOException ex) when (ex.Message == DraftHint)
        {
            throw new IOException($"无法自动归纳全部改动。本次版本为 {version}，当前草稿适用版本为 {draftVersion}。"
                + $"请核对 Local/release-notes.txt 的正文，并将首行设为“适用版本: {version}”后重试。", ex);
        }
    }

    private static async Task<string> GenerateFromGitAsync(string repository, string version, CancellationToken ct)
    {
        var notes = new List<string>();
        string? baseline = await ReadBaselineAsync(repository, ct);
        string[] logArguments = baseline is null
            ? ["log", "-1", "--format=%H"]
            : ["log", "--reverse", "--format=%H", $"{baseline}..HEAD"];
        string commits = await GitAsync(repository, logArguments, ct);
        foreach (string commit in commits.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string files = await GitAsync(repository, ["diff-tree", "--root", "-m", "--no-commit-id", "--name-only", "-r", "-z", commit], ct);
            if (!files.Split('\0', StringSplitOptions.RemoveEmptyEntries).Any(IsProductPath)) continue;
            string message = await GitAsync(repository, ["show", "-s", "--format=%B", commit], ct);
            string[] lines = message.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string[] explicitNotes = lines.Where(line => line.StartsWith("Release-Note:", StringComparison.OrdinalIgnoreCase))
                .Select(line => line["Release-Note:".Length..].Trim()).ToArray();
            string parents = await GitAsync(repository, ["show", "-s", "--format=%P", commit], ct);
            if (parents.Trim().Contains(' ') && explicitNotes.Length == 0) throw new IOException(DraftHint);
            foreach (string line in explicitNotes.Length > 0 ? explicitNotes : lines.Take(1))
            {
                // Source paths and control characters do not belong in customer notes.
                if (line.Length == 0 || line.Any(char.IsControl)
                    || Regex.IsMatch(line, @"(?:[A-Za-z]:[\\/]|\b\S+\.(?:cs|xaml|csproj|ps1|json)\b)", RegexOptions.IgnoreCase))
                    throw new IOException(DraftHint);
                notes.Add(line.TrimStart('-', ' '));
            }
        }

        string status = await GitAsync(repository, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct);
        var changes = ParseChanges(status);
        var movedPaths = await FindUnstagedMovesAsync(repository, changes, ct);
        foreach (var change in changes)
        {
            string state = change.State, path = change.Path;
            string[] paths = change.Paths;
            if (movedPaths.Contains(path)) continue;
            string[] productPaths = paths.Where(IsProductPath).ToArray();
            if (productPaths.Length == 0) continue;
            string diff;
            if (state == "??")
            {
                string file = Path.Combine(repository, path);
                if (new FileInfo(file).Length > 1024 * 1024) throw new IOException(DraftHint);
                diff = string.Join('\n', (await File.ReadAllLinesAsync(file, ct)).Select(line => "+" + line));
            }
            else
                diff = await GitAsync(repository, ["diff", "--no-ext-diff", "--no-textconv", "--find-renames", "--unified=0", "HEAD", "--", .. productPaths], ct);
            var added = new List<string>();
            var removed = new List<string>();
            foreach (string line in diff.Split('\n'))
            {
                if (line.StartsWith('+') && !line.StartsWith("+++")) added.Add(line[1..]);
                if (line.StartsWith('-') && !line.StartsWith("---")) removed.Add(line[1..]);
            }
            if (added.Count == 0 && removed.Count == 0) continue; // Pure rename or metadata only.
            var additions = ReadNames(added);
            var removals = ReadNames(removed);
            string[] newNames = additions.Except(removals, StringComparer.Ordinal).ToArray();
            string[] oldNames = removals.Except(additions, StringComparer.Ordinal).ToArray();
            if (newNames.Length == 0 && oldNames.Length == 0) throw new IOException(DraftHint);
            if (Path.GetExtension(path).Equals(".xaml", StringComparison.OrdinalIgnoreCase)
                && (newNames.Length == 0 || oldNames.Length == 0))
            {
                string before = state == "??" || state.Contains('A') ? ""
                    : await GitAsync(repository, ["show", $"HEAD:{paths[^1]}"], ct);
                string after = File.Exists(Path.Combine(repository, path))
                    ? await File.ReadAllTextAsync(Path.Combine(repository, path), ct) : "";
                if (!XNode.DeepEquals(RemoveEntries(before, oldNames), RemoveEntries(after, newNames)))
                    throw new IOException(DraftHint);
            }
            else throw new IOException(DraftHint);
            notes.AddRange(newNames.Select(name => $"新增“{name}”入口。"));
            notes.AddRange(oldNames.Select(name => $"移除“{name}”入口。"));
        }

        string body = notes.Count == 0 ? "未发现本次新增的客户端功能说明，请核对版本范围后补充发布说明。"
            : string.Join('\n', notes.Distinct(StringComparer.Ordinal).Select(note => "- " + note));
        return $"客户端 {version}\n\n{body}";
    }

    private static List<Change> ParseChanges(string status)
    {
        var changes = new List<Change>();
        string[] records = status.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < records.Length; index++)
        {
            string record = records[index];
            if (record.Length < 4) throw new IOException("无法解析 Git 更改列表。");
            string state = record[..2], path = record[3..];
            if (state.Contains('R') || state.Contains('C'))
            {
                if (++index >= records.Length) throw new IOException("无法解析 Git 文件重命名记录。");
                changes.Add(new(state, path, [path, records[index]]));
            }
            else changes.Add(new(state, path, [path]));
        }
        return changes;
    }

    private static async Task<HashSet<string>> FindUnstagedMovesAsync(string repository, List<Change> changes, CancellationToken ct)
    {
        var additions = new Dictionary<(string Extension, string Text), Queue<string>>();
        var moves = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes.Where(change => change.State == "??" && IsProductPath(change.Path)))
        {
            string file = Path.Combine(repository, change.Path);
            if (new FileInfo(file).Length > 1024 * 1024) throw new IOException(DraftHint);
            var key = (Path.GetExtension(file).ToLowerInvariant(), (await File.ReadAllTextAsync(file, ct)).Replace("\r\n", "\n"));
            if (!additions.TryGetValue(key, out var paths)) additions[key] = paths = new Queue<string>();
            paths.Enqueue(change.Path);
        }
        foreach (var change in changes.Where(change => change.State.Contains('D') && IsProductPath(change.Path)))
        {
            string before = await GitAsync(repository, ["show", $"HEAD:{change.Path}"], ct);
            var key = (Path.GetExtension(change.Path).ToLowerInvariant(), before.Replace("\r\n", "\n"));
            if (additions.TryGetValue(key, out var paths) && paths.TryDequeue(out string? destination))
            {
                moves.Add(change.Path);
                moves.Add(destination);
            }
        }
        return moves;
    }

    private static XElement? RemoveEntries(string text, string[] names)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        XElement root;
        try { root = XElement.Parse(text); }
        catch (System.Xml.XmlException) { throw new IOException(DraftHint); }
        foreach (var element in root.DescendantsAndSelf().Where(element => element.Attributes()
            .Any(attribute => attribute.Name.LocalName == "AutomationProperties.Name" && names.Contains(attribute.Value, StringComparer.Ordinal))).ToArray())
        {
            if (ReferenceEquals(element, root)) return null;
            element.Remove();
        }
        // Empty layout wrappers are not functional changes; other attributes/content must match exactly.
        if (root.Name.LocalName is "Grid" or "StackPanel" or "DockPanel" or "WrapPanel"
            && !root.Nodes().Any() && root.Attributes().All(attribute => attribute.IsNamespaceDeclaration)) return null;
        return root;
    }

    private static HashSet<string> ReadNames(IEnumerable<string> lines)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines)
            foreach (Match match in Regex.Matches(line, "AutomationProperties\\.Name\\s*=\\s*\"([^\"]+)\""))
            {
                string name = match.Groups[1].Value.Trim();
                if (name.Length > 0 && !name.Contains('{') && !name.Contains('&')) result.Add(name);
            }
        return result;
    }

    private static bool IsProductPath(string path)
    {
        string value = path.Replace('\\', '/');
        if (value.EndsWith(".local.props", StringComparison.OrdinalIgnoreCase)) return false;
        string extension = Path.GetExtension(value).ToLowerInvariant();
        if (extension is not (".cs" or ".xaml" or ".csproj" or ".props" or ".ps1")) return false;
        return new[] { "Shared/", "RemoteFiles.Client/", "Transfer.Core/", "Local/Annotations/", "Local/NgFilter/" }
            .Any(prefix => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            || value.Equals("Local/publish-update.ps1", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Local/install-client-update.ps1", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> ReadBaselineAsync(string repository, CancellationToken ct)
    {
        string pointer = Path.Combine(repository, "artifacts", "publish", "current-release.json");
        if (!File.Exists(pointer)) return null;
        using var state = JsonDocument.Parse(await File.ReadAllTextAsync(pointer, ct));
        if (!state.RootElement.TryGetProperty("Manifest", out var property) || property.GetString() is not { } relative) return null;
        string manifest = Path.GetFullPath(Path.Combine(repository, relative));
        string root = Path.GetFullPath(Path.Combine(repository, "artifacts", "updates")) + Path.DirectorySeparatorChar;
        if (!manifest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("发布记录指向工作区外的清单。");
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(manifest, ct));
        var release = json.RootElement;
        if (!release.TryGetProperty("sourceCommit", out var commitProperty)
            || commitProperty.GetString() is not { } commit || !Regex.IsMatch(commit, @"\A[0-9a-f]{40,64}\z")
            || !release.TryGetProperty("sourceDirty", out var dirty) || dirty.ValueKind != JsonValueKind.False) return null;
        string ancestors = await GitAsync(repository, ["rev-list", "HEAD"], ct);
        return ancestors.Split('\n', StringSplitOptions.TrimEntries).Contains(commit, StringComparer.Ordinal) ? commit : null;
    }

    private static async Task<string> GitAsync(string repository, string[] arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo("git") { WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8 };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("无法读取本地更新记录。");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            try { await output; await errors; } catch (OperationCanceledException) { }
            throw;
        }
        string text = await output, error = await errors;
        if (process.ExitCode != 0) throw new IOException("生成更新说明失败：" + error.Trim());
        return text;
    }
}
