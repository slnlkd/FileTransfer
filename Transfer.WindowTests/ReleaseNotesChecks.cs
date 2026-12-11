extern alias RemoteClient;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Settings = RemoteClient::RemoteFiles.Client.EndpointSettingsService;

internal static class ReleaseNotesChecks
{
    public static async Task RunAsync(string temp)
    {
        string repository = Path.Combine(temp, "release-notes-repository");
        Directory.CreateDirectory(repository);
        async Task<string> Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = repository, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            string text = await output, failure = await error;
            if (process.ExitCode != 0) throw new Exception("临时仓库操作失败：" + failure);
            return text.Trim();
        }
        async Task Write(string path, string text)
        {
            string target = Path.Combine(repository, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, text);
        }
        async Task<string> Commit(string message)
        {
            await Git("add", "--all");
            await Git("-c", "user.name=Regression", "-c", "user.email=regression@example.invalid", "commit", "--quiet", "-m", message);
            return await Git("rev-parse", "HEAD");
        }
        var generate = typeof(Settings).Assembly.GetType("RemoteFiles.Client.LocalReleaseBuilder")!
            .GetMethod("GenerateNotesAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Task<string> Notes(CancellationToken ct = default, string version = "2.2.3") => (Task<string>)generate.Invoke(null, [repository, version, ct])!;
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        async Task Baseline(string commit, bool dirty = false)
        {
            await Write("artifacts/updates/2.2.2/manifest.json", JsonSerializer.Serialize(new { sourceCommit = commit, sourceDirty = dirty }));
            await Write("artifacts/publish/current-release.json", JsonSerializer.Serialize(new { Manifest = "artifacts/updates/2.2.2/manifest.json" }));
        }
        try
        {
            await Git("init", "--quiet");
            await Write(".gitignore", "Local/release-notes.txt\nartifacts/\n");
            await Write("Shared/Viewer.xaml", "<Grid/>");
            await Write("Shared/Existing.xaml", "<Grid><Button Name=\"Save\"/></Grid>");
            await Write("Shared/Moving.xaml", "<Grid><Button AutomationProperties.Name=\"迁移测试入口\"/></Grid>");
            string initial = await Commit("最初的图片查看功能");
            await Write("Local/release-notes.txt", "适用版本: 2.2.3\n修复连续标注关闭后迟到结果回填。");
            Check((await Notes()).Contains("修复连续标注关闭后迟到结果回填。"), "干净仓库也必须采用匹配版本草稿");
            await Write("Local/release-notes.txt", "适用版本: 2.2.2\n不能沿用的旧草稿");
            Check((await Notes()).Contains("最初的图片查看功能") && !(await Notes()).Contains("旧草稿"), "旧草稿不得跨版本，旧清单无基线时使用实际提交");
            await Write("Shared/Viewer.xaml", "<Grid><Button AutomationProperties.Name=\"排除匹配的 RecipeNo\"/></Grid>");
            string added = await Commit("新增 RecipeNo 反向筛选\n\nRelease-Note: **RecipeNo 反向筛选**：支持排除包含输入内容的记录。");
            await Baseline(initial);
            await Write("Shared/Viewer.cs", "// first fix");
            await Commit("修复连续标注像素坐标缺失");
            await Write("docs/test.md", "new docs");
            await Commit("更新内部维护说明，不作为客户功能");
            string range = await Notes();
            Check(range.Contains("支持排除包含输入内容的记录") && range.Contains("修复连续标注像素坐标缺失")
                && !range.Contains("最初的图片查看功能") && !range.Contains("内部维护") && !range.Contains(".xaml"),
                "说明必须取前包提交之后的产品变更，采用正文摘要并过滤维护提交");
            await Baseline(added, true);
            Check(!(await Notes()).Contains("支持排除包含输入内容的记录"), "前包含未提交改动时不能冒充可靠提交基线");
            await Baseline(initial);
            await Write("Shared/Viewer.xaml", "<Grid/>");
            await Git("add", "Shared/Viewer.xaml");
            await Write("Shared/New.xaml", "<Button AutomationProperties.Name=\"跳过本批\"/>");
            await Git("mv", "Shared/Viewer.cs", "Shared/Renamed.cs");
            string changed = await Notes();
            Check(changed.Contains("新增“跳过本批”") && changed.Contains("移除“排除匹配的 RecipeNo”")
                && !changed.Contains("Renamed.cs") && !changed.Contains("导航与缩放"), "未提交摘要必须来自真实界面差异，处理暂存、未跟踪和纯搬迁");
            File.Move(Path.Combine(repository, "Shared/Moving.xaml"), Path.Combine(repository, "Shared/Moved.xaml"));
            Check(!(await Notes()).Contains("迁移测试入口"), "未暂存的纯搬迁不能误报新增和移除入口");
            File.Move(Path.Combine(repository, "Shared/Moved.xaml"), Path.Combine(repository, "Shared/Moving.xaml"));
            await Write("Shared/Existing.xaml", "<Grid><Button Name=\"Save\" AutomationProperties.Name=\"保存标注\"/></Grid>");
            try { await Notes(); throw new Exception("补辅助名称不等于新增功能入口"); }
            catch (IOException ex) when (ex.Message.Contains("草稿")) { }
            await Write("Shared/Existing.xaml", "<Grid><Button Name=\"Save\"/></Grid>");
            await Write("Shared/New.xaml", "<Grid Tag=\"unknown change\"><Button AutomationProperties.Name=\"跳过本批\"/></Grid>");
            try { await Notes(); throw new Exception("同文件新增入口不能掩盖其他无法归纳的变化"); }
            catch (IOException ex) when (ex.Message.Contains("草稿")) { }
            await Write("Shared/New.xaml", "<Button AutomationProperties.Name=\"跳过本批\"/>");
            await Write("Shared/Unknown.cs", "public class Unknown { public int Limit => 7; }");
            try { await Notes(version: "2.3.0"); throw new Exception("草稿版本不匹配应提示实际目标版本"); }
            catch (IOException ex) when (ex.Message.Contains("2.3.0") && ex.Message.Contains("2.2.2") && ex.Message.Contains("适用版本: 2.3.0")) { }
            try { await Notes(); throw new Exception("不能理解的代码变更不应生成泛泛说明"); }
            catch (IOException ex) when (ex.Message.Contains("草稿")) { }
            await Write("Local/release-notes.txt", "适用版本: 2.2.3\n实际修复说明。");
            Check((await Notes()).Contains("实际修复说明。"), "有效草稿允许明确描述尚未提交的代码改动");
            File.Delete(Path.Combine(repository, "Local/release-notes.txt"));
            File.Delete(Path.Combine(repository, "Shared/Unknown.cs"));
            await Write("RemoteFiles.Client/publishing.json", "secret-value-must-not-appear");
            await Write("RemoteFiles.Client/endpoint.local.props", "local-secret-must-not-appear");
            Check(!(await Notes()).Contains("secret-value"), "配置内容不得进入摘要");
            await Git("reset", "--hard", "HEAD");
            await Git("clean", "-fd", "--", "Shared", "RemoteFiles.Client");
            string head = await Git("rev-parse", "HEAD");
            await Baseline(head);
            Check(!(await Notes()).Contains("修复连续标注像素坐标缺失"), "相同基线无新改动不能重复旧版本功能");
            string originalBranch = await Git("branch", "--show-current");
            await Git("checkout", "-q", "-b", "notes-merge");
            await Write("Shared/Merge.cs", "// merged fix");
            await Commit("修复断线后的结果回填");
            await Git("checkout", "-q", originalBranch);
            await Write("Shared/Other.cs", "// other fix");
            await Commit("修复重新连接状态");
            await Git("merge", "--no-ff", "notes-merge", "-m", "合并修复\n\nRelease-Note: 修复合并后的连接取消。");
            Check((await Notes()).Contains("修复合并后的连接取消。"), "不能遗漏合并提交自己的客户摘要");
            using var canceled = new CancellationTokenSource(); canceled.Cancel();
            try { await Notes(canceled.Token); throw new Exception("生成说明必须响应取消"); }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
            var normalize = typeof(Settings).Assembly.GetType("RemoteFiles.Client.LocalReleaseBuilder")!
                .GetMethod("NormalizeVersion", BindingFlags.Static | BindingFlags.NonPublic)!;
            Check(Equals(normalize.Invoke(null, ["2.2"]), "2.2.0"), "大版本必须规范为三段版本号");
            string requestedVersion = (string)normalize.Invoke(null, ["2.3"])!;
            await Write("Local/release-notes.txt", "适用版本: 2.3.0\n本次实际改动的说明。");
            string requestedNotes = await Notes(version: requestedVersion);
            Check(requestedNotes.StartsWith("客户端 2.3.0\n") && requestedNotes.Contains("本次实际改动的说明。"),
                "输入 2.3 必须规范成 2.3.0 并采用同版本草稿，不受未知代码改动影响");
            Console.WriteLine("通过：实际提交范围/正文、真实界面差异、版本草稿、非功能过滤、未知改动提示、空范围及取消");
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        }
    }
}
