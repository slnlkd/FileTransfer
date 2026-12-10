extern alias RemoteClient;
using System.IO;
using System.Reflection;
using System.ComponentModel;
using System.Windows;
using Transfer.Core.Remote;
using Settings = RemoteClient::RemoteFiles.Client.EndpointSettingsService;
using Update = RemoteClient::RemoteFiles.Client.ClientUpdateService;
using Session = RemoteClient::RemoteFiles.Client.ClientSession;
using ClientFactory = RemoteClient::RemoteFiles.Client.RemoteFileClientFactory;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;

internal static class ClientServiceChecks
{
    public static async Task RunAsync(string temp)
    {
        string path = Path.Combine(temp, "endpoint-service.json");
        await File.WriteAllTextAsync(path, "{\"Host\":\"localhost\",\"Port\":9501}");
        var service = new Settings(path);
        var old = service.Load();
        if (old.Endpoint != "localhost:9501" || !old.Recent.Contains("localhost:9501")) throw new Exception("旧版连接配置迁移失败");
        await service.SaveAsync("::1", 9501, ["[::1]:9501"]);
        var saved = service.Load();
        if (saved.Endpoint != "[::1]:9501" || !Settings.TryParseEndpoint(saved.Endpoint, out var host, out var port) || host != "::1" || port != 9501)
            throw new Exception("IPv6 地址和最近连接未正确保存恢复");
        if (Settings.TryParseEndpoint("10.100.40.181:65536", out _, out _) || Settings.TryParseEndpoint("missing-port", out _, out _))
            throw new Exception("非法连接地址应被拒绝");
        if (!Update.IsNewer("1.6.16", new Version(1, 6, 9)) || Update.IsNewer("1.6.15", new Version(1, 6, 16))
            || Update.IsNewer("invalid", new Version(1, 6, 16))) throw new Exception("客户端更新版本比较错误");
        Console.WriteLine("通过：连接旧配置、IPv6 与端口验证、最近连接保存及更新版本比较");
        CheckConnectionLifetime();
        CheckWindowComposition(path);
        await CheckCloseDuringHandshakeAsync(path);
        CheckLongUpdateNotes();
        await CheckReleaseNotesAsync(temp);
    }

    private static Type ClientType(string name) => typeof(Settings).Assembly.GetType("RemoteFiles.Client." + name)
        ?? throw new Exception("缺少客户端生命周期服务：" + name);

    private static async Task CheckReleaseNotesAsync(string temp)
    {
        string repository = Path.Combine(temp, "release-notes-repository");
        Directory.CreateDirectory(repository);
        async Task Git(params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git")
            {
                WorkingDirectory = repository, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var process = System.Diagnostics.Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await output;
            if (process.ExitCode != 0) throw new Exception("临时仓库操作失败：" + await error);
            await error;
        }
        async Task Write(string path, string text)
        {
            string target = Path.Combine(repository, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, text);
        }
        var generate = ClientType("LocalReleaseBuilder").GetMethod("GenerateNotesAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        Task<string> Notes(CancellationToken ct = default) => (Task<string>)generate.Invoke(null, [repository, "2.2.3", ct])!;
        try
        {
            await Git("init", "--quiet");
            await Write(".gitignore", "Local/release-notes.txt\n");
            await Write("Shared/Viewers/ImageThumbnailService.cs", "initial thumbnail");
            await Write("Shared/old.cs", "initial tree");
            await Git("add", ".");
            await Git("-c", "user.name=Regression", "-c", "user.email=regression@example.invalid", "commit", "--quiet", "-m", "最近提交的功能说明");
            await Write("Local/release-notes.txt", "历史版本的无关长说明");
            string clean = await Notes();
            if (!clean.Contains("最近提交的功能说明") || clean.Contains("历史版本")) throw new Exception("干净仓库应回退最近提交而不带入草稿");
            await Write("Shared/Viewers/ImageThumbnailService.cs", "changed thumbnail");
            Directory.CreateDirectory(Path.Combine(repository, "Shared/Browser"));
            await Git("mv", "Shared/old.cs", "Shared/Browser/RemoteTreeHelper.cs");
            await Write("RemoteFiles.Client/Reports/NewQuery.cs", "untracked report");
            string changed = await Notes();
            if (changed.Contains("历史版本") || changed.Contains(".cs") || !changed.Contains("缩略图") || !changed.Contains("报表") || !changed.Contains("目录"))
                throw new Exception("发布说明应按 staged/unstaged/untracked 实际功能生成摘要，不能重复旧草稿或列源码路径");
            await Write("RemoteFiles.Client/Reports/NgImageExportWindow.xaml", "untracked export");
            string export = await Notes();
            if (!export.Contains("NG 图片导出") || export.Contains("图片浏览"))
                throw new Exception("NG 图片导出应按功能摘要，不能落到图片浏览类别");
            await Write("Local/release-notes.txt", "适用版本: 2.2.2\n旧版本草稿");
            if ((await Notes()).Contains("旧版本草稿")) throw new Exception("其他版本草稿不应复用");
            await Write("Local/release-notes.txt", "适用版本: 2.2.3\n修复加载图片时关闭窗口的异常。");
            string current = await Notes();
            if (!current.Contains("修复加载图片时关闭窗口的异常。") || current.Contains("适用版本") || current.Contains(".cs"))
                throw new Exception("当前版本草稿应只输出客户可读正文");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            try { await Notes(canceled.Token); throw new Exception("生成说明应响应取消"); }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
            var normalize = ClientType("LocalReleaseBuilder").GetMethod("NormalizeVersion", BindingFlags.Static | BindingFlags.NonPublic)!;
            if (!Equals(normalize.Invoke(null, ["2.2"]), "2.2.0")) throw new Exception("大版本应规范为三段版本号");
            Console.WriteLine("通过：发布说明实际更改摘要、重命名、版本草稿隔离、最近提交回退、图片导出归类、取消及大版本格式");
        }
        finally
        {
            // Git 对象为只读文件，恢复本测试目录属性后交给测试宿主清理。
            foreach (string file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    private static void CheckConnectionLifetime()
    {
        var type = ClientType("ClientSession");
        var factory = Activator.CreateInstance(ClientType("RemoteFileClientFactory"));
        using var session = (IDisposable)Activator.CreateInstance(type, factory)!;
        object? Call(string name, params object[] args) => type.GetMethod(name)!.Invoke(session, args);
        CancellationToken Token(string name) => (CancellationToken)type.GetProperty(name)!.GetValue(session)!;
        var lifetime = Token("LifetimeToken");
        var first = (RemoteFileClient)Call("BeginConnection", "localhost", 9501)!;
        var firstToken = Token("ConnectionToken");
        var second = (RemoteFileClient)Call("BeginConnection", "localhost", 9501)!;
        if (!firstToken.IsCancellationRequested || Token("ConnectionToken").IsCancellationRequested || ReferenceEquals(first, second))
            throw new Exception("同地址重连必须取消旧会话并创建独立端点");
        var secondToken = Token("ConnectionToken");
        Call("Disconnect");
        if (!secondToken.IsCancellationRequested || type.GetProperty("Client")!.GetValue(session) is not null || lifetime.IsCancellationRequested)
            throw new Exception("断开连接应取消请求但保留窗口生命周期");
        Call("BeginConnection", "localhost", 9502);
        var lastToken = Token("ConnectionToken");
        session.Dispose(); session.Dispose();
        if (!lastToken.IsCancellationRequested || !lifetime.IsCancellationRequested)
            throw new Exception("释放窗口会话必须取消连接和生命周期");
        try { Call("BeginConnection", "localhost", 9501); throw new Exception("已释放会话不应允许重新连接"); }
        catch (TargetInvocationException ex) when (ex.InnerException is ObjectDisposedException) { }
        if (!Equals(typeof(Update).GetProperty("CurrentVersion")!.GetValue(new Update()), typeof(Update).Assembly.GetName().Version))
            throw new Exception("更新比较必须读取客户端程序集版本");
        Console.WriteLine("通过：同地址重连隔离、断开取消、重复释放及客户端程序集版本");
    }

    private static void CheckWindowComposition(string settingsPath)
    {
        var type = ClientType("ClientServices");
        using var services = (IDisposable)type.GetMethod("Create")!.Invoke(null, [settingsPath])!;
        var window = (Window)type.GetMethod("CreateMainWindow")!.Invoke(services, null)!;
        if (!ReferenceEquals(window, type.GetMethod("CreateMainWindow")!.Invoke(services, null)))
            throw new Exception("每个客户端容器只能创建一个主窗口");
        window.Left = -32000; window.Top = -32000; window.ShowActivated = false; window.ShowInTaskbar = false;
        window.Show();
        var session = window.GetType().GetField("session", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
        var lifetime = (CancellationToken)session.GetType().GetProperty("LifetimeToken")!.GetValue(session)!;
        CancelEventHandler cancelClosing = (_, e) => e.Cancel = true;
        window.Closing += cancelClosing;
        window.Close();
        if (lifetime.IsCancellationRequested || !window.IsVisible) throw new Exception("取消关闭不能提前释放会话");
        window.Closing -= cancelClosing;
        window.Close();
        if (!lifetime.IsCancellationRequested) throw new Exception("实际关闭后必须释放会话");
        if (!window.Title.Contains(typeof(Settings).Assembly.GetName().Version!.ToString(3)))
            throw new Exception("窗口标题不能读取测试宿主版本");
        Console.WriteLine("通过：统一容器创建窗口、取消关闭保留会话、实际关闭释放会话及标题版本");
    }

    private static async Task CheckCloseDuringHandshakeAsync(string settingsPath)
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        using var session = new Session(new ClientFactory());
        var window = new ClientWindow(new Settings(settingsPath), new Update(), session)
        { Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            ((System.Windows.Controls.ComboBox)window.FindName("EndpointBox")).Text = $"127.0.0.1:{port}";
            ((System.Windows.Controls.Button)window.FindName("ConnectButton")).RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Transfer.Core.Wire.ReadAsync<RemoteRequest>(peer.GetStream(), timeout.Token);
            window.Close();
            if (await peer.GetStream().ReadAsync(new byte[1], timeout.Token) != 0)
                throw new Exception("关窗后握手请求应被取消并断开连接");
            Console.WriteLine("通过：服务端握手未响应时关窗立即取消网络请求");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            listener.Stop();
        }
    }

    private static void CheckLongUpdateNotes()
    {
        var type = ClientType("UpdateConfirmationWindow");
        var owner = new Window { Width = 600, Height = 500, Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false };
        owner.Show();
        Window? dialog = null;
        try
        {
            string notes = string.Join('\n', Enumerable.Repeat("这是一条很长的客户端更新说明，需要滚动阅读并保持按钮始终可见。", 200));
            dialog = (Window)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, [owner, new RemoteUpdateInfo("2.2.2", "client.zip", "", 0, notes), new Version(2, 2, 1)], null)!;
            dialog.Show(); dialog.UpdateLayout();
            if (dialog.SizeToContent != SizeToContent.Manual || dialog.ResizeMode != ResizeMode.NoResize || dialog.ActualHeight > 440)
                throw new Exception("更新确认窗应固定尺寸，不能随发布说明增长");
            var text = (System.Windows.Controls.RichTextBox)dialog.FindName("ReleaseNotes");
            var accept = (System.Windows.Controls.Button)dialog.FindName("ConfirmUpdate");
            if ((string?)text.GetType().GetProperty("Text")!.GetValue(text) != notes || text.VerticalScrollBarVisibility != System.Windows.Controls.ScrollBarVisibility.Auto
                || text.ExtentHeight <= text.ViewportHeight)
                throw new Exception("长更新说明应完整保留并提供内部滚动");
            Point position = accept.TranslatePoint(new Point(), dialog);
            if (!accept.IsVisible || position.Y < 0 || position.Y + accept.ActualHeight > dialog.ActualHeight)
                throw new Exception("更新确认按钮必须位于可见窗口内");
            text.ScrollToEnd(); dialog.UpdateLayout();
            if (accept.TranslatePoint(new Point(), dialog) != position) throw new Exception("滚动说明不应移动底部按钮");
            Console.WriteLine("通过：长更新说明固定窗口、内部滚动和按钮始终可见");
        }
        finally { dialog?.Close(); owner.Close(); }
    }
}
