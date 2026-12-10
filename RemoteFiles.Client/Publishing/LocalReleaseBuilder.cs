using System.Diagnostics;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace RemoteFiles.Client;

internal static class LocalReleaseBuilder
{
    internal static string NormalizeVersion(string value)
    {
        if (!Version.TryParse(value.Trim(), out var version) || version.Revision >= 0
            || version.Major > 65534 || version.Minor > 65534 || version.Build > 65534)
            throw new IOException("请输入版本号，例如 2.2 或 2.2.0。");
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build)).ToString(3);
    }
    internal static string NextVersion(string repository, string serverVersion)
    {
        var project = XDocument.Load(Path.Combine(repository, "RemoteFiles.Client", "RemoteFiles.Client.csproj"));
        var versions = new List<Version> { Version.Parse(serverVersion),
            Version.Parse(project.Descendants("Version").First().Value) };
        string packages = Path.Combine(repository, "artifacts", "updates");
        if (Directory.Exists(packages))
            foreach (string directory in Directory.GetDirectories(packages))
                if (Version.TryParse(Path.GetFileName(directory), out var version)) versions.Add(version);
        var latest = versions.Max()!;
        if (latest.Build >= 65534) throw new IOException("补丁版本号已达到上限，请先调整项目版本。");
        return $"{latest.Major}.{latest.Minor}.{Math.Max(0, latest.Build) + 1}";
    }

    internal static async Task<string> GenerateNotesAsync(string repository, string version, CancellationToken ct)
    {
        string status = await ReadGitAsync(repository, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct);
        var paths = new List<string>();
        string[] records = status.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int index = 0; index < records.Length; index++)
        {
            string record = records[index];
            if (record.Length < 4) throw new IOException("无法解析 Git 更改列表。");
            string state = record[..2];
            string path = record[3..];
            if (state.Contains('R') || state.Contains('C'))
            {
                if (++index >= records.Length) throw new IOException("无法解析 Git 文件重命名记录。");
                paths.Add(records[index]);
                paths.Add(path);
                continue;
            }
            paths.Add(path);
        }
        string draft = Path.Combine(repository, "Local", "release-notes.txt");
        if (paths.Count > 0 && File.Exists(draft))
        {
            string content = (await File.ReadAllTextAsync(draft, ct)).Trim();
            string[] parts = content.Split('\n', 2);
            // 草稿必须明确绑定本次版本；无版本的历史草稿不能跨版本复用。
            if (parts.Length == 2 && parts[0].Trim() == $"适用版本: {version}" && parts[1].Trim().Length > 0)
                return $"客户端 {version}\n\n{parts[1].Trim()}";
        }
        string notes = paths.Count > 0 ? SummarizeChanges(paths)
            : (await ReadGitAsync(repository, ["log", "-1", "--format=%s"], ct)).Trim();
        return $"客户端 {version}\n\n{notes}";
    }

    private static string SummarizeChanges(IEnumerable<string> paths)
    {
        var summaries = new HashSet<string>(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string value = path.Replace('\\', '/').ToLowerInvariant();
            if (value.Contains("publishing.json") || value.EndsWith(".local.props")) continue;
            string summary = value switch
            {
                _ when value.Contains("releasenotes") => "**更新说明**：重点内容加粗突出，保留完整说明和内部滚动阅读。",
                _ when value.Contains("thumbnail") => "调整缩略图加载、缓存与资源释放逻辑。",
                _ when value.Contains("/publishing/") || value.Contains("publish-update") || value.Contains("publishing.example") => "调整客户端版本准备、发布说明及多服务器发布流程。",
                _ when value.Contains("/updates/") => "调整客户端更新检查、升级提示与安装流程。",
                _ when value.Contains("ngoverview") || value.Contains("ngprogress") || value.Contains("ngdayrow") => "**NG 总览**：优化日期分组、批次状态与连续标注入口，展示查询日期内各机型 NG 统计。",
                _ when value.Contains("ngimageexport") || value.Contains("ng-image-export") => "**NG 图片导出**：按日期、机型、机台及 Recipe 查询并跨服务器批量导出图片。",
                _ when value.Contains("report") => "调整标注报表的查询、筛选与结果展示。",
                _ when value.Contains("annotation") || value.Contains("/annotations/") => "调整图片标注、已有记录及标注列表交互。",
                _ when value.Contains("image") || value.Contains("/viewers/") => "调整图片浏览、导航与缩放交互。",
                _ when value.Contains("browser") || value.Contains("breadcrumb") || value.Contains("treehelper") => "调整远程文件目录导航、路径显示与操作菜单。",
                _ when value.StartsWith("transfer.core/") => "调整文件传输、服务端查询及底层资源管理逻辑。",
                _ when value.StartsWith("transfer.windowtests/") || value.StartsWith("transfer.smoketests/") => "补充程序行为和兼容性回归检查。",
                _ when value.StartsWith("docs/") || value.EndsWith(".md") => "更新使用说明与维护文档。",
                _ when value.Contains("theme") || value.Contains("controls") => "调整界面控件与主题样式。",
                _ => "调整程序配置、构建及相关功能实现。"
            };
            summaries.Add(summary);
        }
        return summaries.Count == 0 ? "本轮仅有本地配置调整。" : string.Join('\n', summaries.Select(text => "- " + text));
    }

    private static async Task<string> ReadGitAsync(string repository, string[] arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("无法读取本地更新记录。");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        string text = await output;
        string error = await errors;
        if (process.ExitCode != 0) throw new IOException("生成更新说明失败：" + error.Trim());
        return text;
    }

    internal static bool IsRepository(string path) => !string.IsNullOrWhiteSpace(path)
        && File.Exists(Path.Combine(path, "FileTransfer.sln"))
        && File.Exists(Path.Combine(path, "Local", "publish-update.ps1"));

    internal static string FindLocalRepository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (IsRepository(directory.FullName)) return directory.FullName;
        return "";
    }

    internal static string PackageDirectory(string repository, string version) =>
        Path.Combine(repository, "artifacts", "updates", version);

    internal static async Task<string> BuildAsync(string repository, string version, string notes, string logPath,
        IProgress<(double Percent, string Status)> progress, CancellationToken ct)
    {
        string package = PackageDirectory(repository, version);
        if (Directory.Exists(package)) throw new IOException("这个版本的产物已存在。请换一个版本号，或选择已有包上传。");
        string logDirectory = Path.GetDirectoryName(logPath)!;
        Directory.CreateDirectory(logDirectory);
        string notesFile = Path.ChangeExtension(logPath, ".notes.txt");
        var scratch = Directory.CreateDirectory(Path.ChangeExtension(logPath, ".tmp"));
        await using var log = new StreamWriter(logPath) { AutoFlush = true };
        try
        {
            await File.WriteAllTextAsync(notesFile, notes, Encoding.UTF8, ct);
            await RunAsync("dotnet", ["build", "FileTransfer.sln", "-c", "Release", "-v", "quiet"],
                "Release 构建", 5, repository, scratch.FullName, log, progress, ct);
            await RunAsync("dotnet", ["run", "--project", "Transfer.SmokeTests", "-c", "Release", "--no-build"],
                "冒烟测试", 22, repository, scratch.FullName, log, progress, ct);
            await RunAsync("pwsh.exe", ["-NoProfile", "-NonInteractive", "-File",
                    Path.Combine(repository, "Local", "publish-update.ps1"), "-Version", version, "-NotesFile", notesFile],
                "生成客户版更新包", 62, repository, scratch.FullName, log, progress, ct);
        }
        finally
        {
            try { File.Delete(notesFile); scratch.Delete(true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await log.WriteLineAsync($"清理本次发版的临时文件失败：{ex.Message}");
            }
        }

        string manifest = Path.Combine(package, "manifest.json");
        if (!File.Exists(manifest)) throw new IOException("打包未生成 manifest.json。");
        return manifest;
    }

    private static async Task RunAsync(string program, string[] arguments, string step, int percent, string repository, string scratch,
        StreamWriter log, IProgress<(double Percent, string Status)> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        progress.Report((percent, step));
        await log.WriteLineAsync($"[{DateTime.Now:HH:mm:ss}] {step}");
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = repository,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["TEMP"] = scratch;
        start.Environment["TMP"] = scratch;
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process process;
        try { process = Process.Start(start) ?? throw new IOException($"无法启动 {program}。"); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            string dependency = program == "pwsh.exe" ? "PowerShell 7" : ".NET SDK";
            throw new IOException($"找不到 {program}，请确认本机已安装 {dependency} 并加入 PATH。", ex);
        }
        using var running = process;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync();
            throw;
        }
        finally
        {
            await log.WriteLineAsync(await output);
            await log.WriteLineAsync(await errors);
        }
        if (process.ExitCode != 0) throw new IOException($"{step}失败，退出码 {process.ExitCode}。请查看本地日志。");
    }
}
