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

    private static Task CheckReleaseNotesAsync(string temp) => ReleaseNotesChecks.RunAsync(temp);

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
