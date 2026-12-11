extern alias RemoteClient;
using System.IO;
using System.Reflection;
using Transfer.Core.Remote;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;

internal static class NgImageExportChecks
{
    private sealed class InlineProgress(Action<object> report) : IProgress<object>
    {
        public void Report(object value) => report(value);
    }

    public static async Task RunAsync(string temp)
    {
        string root = Path.Combine(temp, "ng-export-files");
        string source = Path.Combine(root, "source"), destination = Path.Combine(root, "export");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        DateTime day = new(2026, 12, 9);
        const string name = "20261209230201835_AI请求1.jpg";
        byte[] first = [1, 2, 3, 4], other = [4, 3, 2, 1];
        foreach (string directory in new[] { "616/EQ1/SaveImages/20261209/181_3", "616/EQ1/20261209/181_3", "616/EQ1/SaveImages/20261209/182_3", "616/EQ1/SaveImages/20261209/183_3" })
        {
            string path = Path.Combine(source, directory);
            Directory.CreateDirectory(path);
            await File.WriteAllBytesAsync(Path.Combine(path, name), directory.EndsWith("181_3") ? first : other);
        }
        bool includeEmptyRecipe = false;
        await using var server = new RemoteFileService(source) { NgImageExportQuery = Rows };
        server.Start(0);
        var client = new RemoteFileClient("127.0.0.1", server.Port);
        var type = typeof(ClientWindow).Assembly.GetType("RemoteFiles.Client.NgImageExportViewModel", true)!;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var model = Activator.CreateInstance(type, flags, null,
            [client, new[] { $"127.0.0.1:{server.Port}" }, new Func<string, int, RemoteFileClient>((host, port) => new(host, port))], null)!;
        async Task<object?> Invoke(string method, params object[] arguments)
        {
            if (method == "QueryAsync" && arguments.Length == 3) arguments = [.. arguments, false];
            var task = (Task)type.GetMethod(method)!.Invoke(model, arguments)!;
            await task;
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }
        int Number(object result, string property) => (int)result.GetType().GetProperty(property)!.GetValue(result)!;
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        var progress = new InlineProgress(_ => { });
        await Invoke("QueryAsync", new NgImageExportFilter(day, day), new Progress<int>(), CancellationToken.None);
        var result = (await Invoke("ExportAsync", destination, progress, CancellationToken.None))!;
        Check(Number(result, "Saved") == 2 && Number(result, "Failed") == 0,
            "NG 导出：跨兼容目录的相同图片应只保存一次，同名不同内容图片必须保留");
        Check(Number(result, "Skipped") == 1 && Number(result, "Total") == 3, "NG 导出：跳过数与处理总数应保持一致");
        string output = Path.Combine(destination, "20261209_616", "高倍");
        Check(Directory.GetFiles(output).Length == 2 && File.ReadAllBytes(Path.Combine(output, name)).SequenceEqual(first),
            "NG 导出：原文件内容不得被重名图片覆盖");
        string collision = Path.Combine(output, Path.GetFileNameWithoutExtension(name) + "_2.jpg");
        Check(File.ReadAllBytes(collision).SequenceEqual(other), "NG 导出：不同内容应使用序号保留");
        File.Move(collision, Path.Combine(output, Path.GetFileNameWithoutExtension(name) + "_3.jpg"));
        result = (await Invoke("ExportAsync", destination, progress, CancellationToken.None))!;
        Check(Number(result, "Saved") == 0 && Number(result, "Skipped") == 3 && Directory.GetFiles(output).Length == 2,
            "NG 导出：重复导出及序号有空缺时都不能再次复制相同图片");

        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "R"), new Progress<int>(), CancellationToken.None);
        string recipes = Path.Combine(root, "recipes"); Directory.CreateDirectory(recipes);
        result = (await Invoke("ExportAsync", recipes, progress, CancellationToken.None))!;
        Check(Number(result, "Saved") == 4 && Number(result, "Skipped") == 2,
            "NG 导出：相同图片在不同 Recipe 目录中独立整理，不能跨 Recipe 合并");
        Check(Directory.GetFiles(recipes, "*.jpg", SearchOption.AllDirectories).Length == 4,
            "NG 导出：Recipe 分组目录及实际文件数量应一致");

        using var cancel = new CancellationTokenSource();
        var cancelProgress = new InlineProgress(value =>
        {
            if ((string?)value.GetType().GetProperty("Stage")!.GetValue(value) == "正在导出") cancel.Cancel();
        });
        string cancelled = Path.Combine(root, "cancelled"); Directory.CreateDirectory(cancelled);
        result = (await Invoke("ExportAsync", cancelled, cancelProgress, cancel.Token))!;
        Check((bool)result.GetType().GetProperty("Cancelled")!.GetValue(result)!
            && !Directory.EnumerateFiles(cancelled, "*", SearchOption.AllDirectories).Any(),
            "NG 导出：取消后应停止保存并清理下载暂存文件");
        Check(!Directory.EnumerateFiles(root, ".ng-export-*", SearchOption.AllDirectories).Any(), "NG 导出：成功/跳过/取消后不能遗留暂存文件");
        includeEmptyRecipe = true;
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: " r1 "), new Progress<int>(), CancellationToken.None, true);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 3,
            "反向筛选忽略大小写及输入首尾空格，并保留不匹配行（包括空 Recipe）");
        string excluded = Path.Combine(root, "excluded"); Directory.CreateDirectory(excluded);
        result = (await Invoke("ExportAsync", excluded, progress, CancellationToken.None))!;
        Check(Number(result, "Saved") == 4 && Number(result, "Failed") == 0
            && Directory.GetFiles(Path.Combine(excluded, "20261209_616", "R2"), "*.jpg", SearchOption.AllDirectories).Length == 2
            && !Directory.Exists(Path.Combine(excluded, "20261209_616", "R1"))
            && Directory.GetFiles(Path.Combine(excluded, "20261209_616", "高倍"), "*.jpg").Length == 2
            && File.Exists(Path.Combine(excluded, "20261209_616", "高倍", name)),
            "反向筛选导出只能包含 R2 及空 Recipe，不得混入同批 R1，空 Recipe 不能漏图");
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "r1"), new Progress<int>(), CancellationToken.None);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 2, "切回普通模式应恢复包含匹配");
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "R"), new Progress<int>(), CancellationToken.None, true);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 2, "排除全部非空 Recipe 后仍应保留空 Recipe 批次");
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "missing"), new Progress<int>(), CancellationToken.None);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 0, "普通模式无匹配时应返回零批");
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "missing"), new Progress<int>(), CancellationToken.None, true);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 3, "排除不存在的 Recipe 应保留全部批次");
        await Invoke("QueryAsync", new NgImageExportFilter(day, day, RecipeNo: "  "), new Progress<int>(), CancellationToken.None, true);
        Check((int)type.GetProperty("BatchCount")!.GetValue(model)! == 3 && type.GetProperty("RecipeCount")!.GetValue(model) is null,
            "空白条件即使传入排除模式也应按无筛选处理");
        Console.WriteLine("通过：RecipeNo 正反筛选、大小写、空白、多 Recipe 同批及实际导出内容");
        Console.WriteLine("通过：NG 图片同名内容去重、异图保留、重复导出、序号空缺、Recipe 隔离和取消清理");

        async IAsyncEnumerable<NgImageExportRow> Rows(NgImageExportFilter filter,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            if (filter.RecipeNo.Length != 0) throw new Exception("Recipe 筛选必须在客户端处理以兼容旧服务端");
            foreach (string batch in new[] { "181_3", "182_3" })
                foreach (string recipe in new[] { "R1", "R2" })
                {
                    ct.ThrowIfCancellationRequested();
                    yield return new(day, "616", "EQ1", batch, recipe, "127.0.0.1");
                }
            if (includeEmptyRecipe)
            {
                yield return new(day, "616", "EQ1", "181_3", "", "127.0.0.1");
                yield return new(day, "616", "EQ1", "183_3", "", "127.0.0.1");
            }
        }
    }
}
