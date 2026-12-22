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
        var source = Version.Parse(NormalizeVersion(project.Descendants("Version").First().Value));
        var versions = new List<Version> { Version.Parse(serverVersion) };
        string packages = Path.Combine(repository, "artifacts", "updates");
        if (Directory.Exists(packages))
            foreach (string directory in Directory.GetDirectories(packages))
                if (Version.TryParse(Path.GetFileName(directory), out var version)) versions.Add(version);
        var latest = versions.Max()!;
        // 首次发布新主线时直接使用源码版本，已生成的版本仍不可复用。
        if (source > latest) return source.ToString(3);
        if (latest.Build >= 65534) throw new IOException("补丁版本号已达到上限，请先调整项目版本。");
        return $"{latest.Major}.{latest.Minor}.{Math.Max(0, latest.Build) + 1}";
    }

    internal static Task<string> GenerateNotesAsync(string repository, string version, CancellationToken ct)
        => ReleaseNotesGenerator.GenerateAsync(repository, version, ct);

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
