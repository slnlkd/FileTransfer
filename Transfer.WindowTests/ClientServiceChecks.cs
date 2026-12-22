extern alias RemoteClient;
using System.IO;
using System.Reflection;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClientBrowser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using ClientTheme = RemoteClient::Transfer.Desktop.ThemeManager;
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
        await CheckFilesShellAsync(temp);
        await ServerTabsChecks.RunAsync(temp);
        await NgPreviewChecks.RunAsync(temp);
        await CheckWindowCompositionAsync(temp, path);
        await CheckCloseDuringHandshakeAsync(path);
        await CheckLongUpdateNotesAsync();
        await CheckClassicAsync(temp);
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

    private static async Task CheckWindowCompositionAsync(string temp, string settingsPath)
    {
        string root = Path.Combine(temp, "composition-root");
        Directory.CreateDirectory(root);
        await using var service = new RemoteFileService(root);
        service.Start(0);
        var type = ClientType("ClientServices");
        using var services = (IDisposable)type.GetMethod("Create")!.Invoke(null, [settingsPath])!;
        var window = (Window)type.GetMethod("CreateMainWindow")!.Invoke(services, null)!;
        if (!ReferenceEquals(window, type.GetMethod("CreateMainWindow")!.Invoke(services, null)))
            throw new Exception("每个客户端容器只能创建一个主窗口");
        window.Left = -32000; window.Top = -32000; window.ShowActivated = false; window.ShowInTaskbar = false;
        window.Show();
        await FlushAsync(window);
        if (window.FindName("Browser") is not null
            || ((FrameworkElement)window.FindName("EmptyGuide")).Visibility != Visibility.Visible)
            throw new Exception("客户端应以空连接引导启动，不自动创建服务器标签");
        ((TextBox)window.FindName("EndpointBox")).Text = $"127.0.0.1:{service.Port}";
        ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 300 && (window.FindName("Browser") is null
            || !((TextBlock)window.FindName("StatusText")).Text.StartsWith("已连接")); i++) await Task.Delay(20);
        if (window.FindName("Browser") is null) throw new Exception("连接后应创建并启用服务器标签浏览器");
        var tabs = ((System.Collections.IEnumerable)window.GetType()
            .GetField("tabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!).Cast<object>().ToArray();
        if (tabs.Length != 1) throw new Exception("连接一个服务端应只创建一个标签");
        var session = tabs[0].GetType().GetProperty("Session")!.GetValue(tabs[0])!;
        var lifetime = (CancellationToken)session.GetType().GetProperty("LifetimeToken")!.GetValue(session)!;
        CancelEventHandler cancelClosing = (_, e) => e.Cancel = true;
        window.Closing += cancelClosing;
        window.Close();
        if (lifetime.IsCancellationRequested || !window.IsVisible) throw new Exception("取消关闭不能提前释放会话");
        window.Closing -= cancelClosing;
        window.Close();
        await FlushAsync(window);
        if (!lifetime.IsCancellationRequested) throw new Exception("实际关闭后必须释放会话");
        if (!window.Title.Contains(typeof(Settings).Assembly.GetName().Version!.ToString(3)))
            throw new Exception("窗口标题不能读取测试宿主版本");
        Console.WriteLine("通过：统一容器创建窗口、空连接引导、取消关闭保留会话、实际关闭释放会话及标题版本");
    }

    private static async Task CheckFilesShellAsync(string temp)
    {
        string root = Path.Combine(temp, "共享目录");
        foreach (int number in Enumerable.Range(1, 16))
            Directory.CreateDirectory(Path.Combine(root, "616", "01号机", "NG", "20261215", $"{181 + (number - 1) / 8}_{1 + (number - 1) % 8}"));
        Directory.CreateDirectory(Path.Combine(root, "616", "02号机"));
        await using var service = new RemoteFileService(root);
        service.Start(0);
        var window = new ClientWindow(Path.Combine(temp, "files-shell.json"))
        {
            Width = 1280, Height = 837, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -12000, Top = 0, ShowInTaskbar = false, ShowActivated = false
        };
        ClientBrowser ActiveBrowser() => (ClientBrowser)(window.FindName("Browser") ?? throw new Exception("没有活动浏览器"));
        Button ButtonOf(string name) => (Button)(window.FindName(name) ?? ActiveBrowser().FindName(name));
        void Click(string name)
        {
            var button = ButtonOf(name);
            if (!button.IsEnabled || !button.IsVisible) throw new Exception("不可操作：" + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task WaitFor(Func<bool> ready, string? detail = null)
        {
            for (int i = 0; i < 300 && !ready(); i++) await Task.Delay(20);
            if (!ready()) throw new Exception("Files 外壳操作超时：" + (window.FindName("Browser") is ClientBrowser b ? b.PageTitle : "(空引导)") + (detail is null ? "" : "；" + detail));
            await FlushAsync(window);
        }
        bool initial = ClientTheme.IsDark;
        try
        {
            window.Show();
            await FlushAsync(window);
            if (window.FindName("Browser") is not null
                || ((FrameworkElement)window.FindName("EmptyGuide")).Visibility != Visibility.Visible
                || ButtonOf("AddServerTabButton") is not { IsVisible: true })
                throw new Exception("空窗口应显示连接引导和加号入口");
            var addButton = ButtonOf("AddServerTabButton");
            addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FlushAsync(window);
            if (window.FindName("ServerChooserPopup") is not Popup { IsOpen: true } chooser
                || ((TextBox)window.FindName("EndpointBox")).IsVisible != true
                || ButtonOf("ConnectButton").IsVisible != true)
                throw new Exception("点击加号应展开服务器选择弹层");
            ((TextBox)window.FindName("EndpointBox")).Text = $"127.0.0.1:{service.Port}";
            Click("ConnectButton");
            await WaitFor(() => window.FindName("Browser") is ClientBrowser b && b.IsEnabled && !b.IsBusy
                && ((DataGrid)b.FindName("FileGrid")).Items.Count == 1, "等待连接完成");
            if (chooser.IsOpen) throw new Exception("连接成功后应关闭服务器选择弹层");
            var browser = ActiveBrowser();
            var grid = (DataGrid)browser.FindName("FileGrid");
            var sidebar = (Border)browser.FindName("SidebarPane");
            var commands = (Border)browser.FindName("CommandBar");
            var path = (Border)browser.FindName("PathBar");
            if (((FrameworkElement)window.FindName("EmptyGuide")).Visibility == Visibility.Visible
                || ((StackPanel)window.FindName("ServerTabs")).Children.Count != 1)
                throw new Exception("连接后应生成一个服务器标签并隐藏空引导");
            var reports = (StackPanel)window.FindName("ReportActions");
            var utilities = (Border)window.FindName("UtilityActions");
            if (((Decorator)browser.FindName("SidebarSlot")).Child != reports ||
                ((Decorator)browser.FindName("SettingsSlot")).Child != utilities ||
                !ButtonOf("BrowseShortcut").IsVisible || !ButtonOf("NgShortcut").IsVisible)
                throw new Exception("侧栏应显示浏览、NG、报表导出和底部操作");
            if (Selector.GetIsSelected(ButtonOf("BrowseShortcut")) || ((TreeView)browser.FindName("FolderTree")).SelectedItem is null)
                throw new Exception("根目录只应在目录树显示选中标记");
            var quick = (ToggleButton)browser.FindName("QuickToggle");
            quick.IsChecked = false;
            await FlushAsync(window);
            if (reports.IsVisible || ButtonOf("NgShortcut").IsVisible || !utilities.IsVisible ||
                !((TreeView)browser.FindName("FolderTree")).IsVisible)
                throw new Exception("折叠快速访问只应隐藏三个快捷入口");
            quick.IsChecked = true;
            await FlushAsync(window);
            if (!reports.IsVisible || !ButtonOf("NgShortcut").IsVisible || utilities.Child != window.FindName("SettingsButton"))
                throw new Exception("快速访问或底部设置未恢复");
            var crumbs = (Panel)browser.FindName("Breadcrumb");
            if (crumbs.Children.Count != 1 || crumbs.Children[0] is not Button { Content: TextBlock rootLabel }
                || crumbs.ToolTip as string != $"127.0.0.1:{service.Port}/{rootLabel.Text}")
                throw new Exception("地址栏应从共享根开始，完整路径保留服务器地址");
            if (ButtonOf("HistoryBack").IsEnabled || ButtonOf("DownloadButton").IsEnabled ||
                Math.Abs(path.ActualHeight - 34) > 1 || Math.Abs(commands.ActualHeight - 40) > 1 ||
                Math.Abs(sidebar.TranslatePoint(new Point(), browser).Y - commands.TranslatePoint(new Point(), browser).Y) > 1)
                throw new Exception("Files 地址栏、侧栏或命令栏初始状态不符");
            Click("SidebarToggle");
            window.UpdateLayout();
            if (sidebar.IsVisible || !reports.IsVisible || !utilities.IsVisible || reports.Orientation != Orientation.Horizontal ||
                reports.Children.OfType<Button>().Any(button => button.ActualHeight < 32))
                throw new Exception("收起侧栏时应把常用命令移至工具栏");
            Click("SidebarToggle");
            window.UpdateLayout();
            foreach (var name in new[] { "616", "01号机", "NG", "20261215" })
                await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(entry => entry.Name == name));
            await FlushAsync(window);
            Click("HistoryBack");
            await WaitFor(() => !browser.IsBusy && browser.PageTitle == "NG");
            Click("HistoryForward");
            await WaitFor(() => !browser.IsBusy && grid.Items.Count == 16);
            grid.SelectedItem = grid.Items.Cast<RemoteEntry>().Single(entry => entry.Name == "182_3");
            await FlushAsync(window);
            if (grid.ItemContainerGenerator.ContainerFromItem(grid.SelectedItem) is not DataGridRow row ||
                Math.Abs(row.ActualHeight - 30) > 1)
                throw new Exception("实际列表行距应为 30 DIP，选中背景留白不应额外撑高");
            if (!ButtonOf("DownloadButton").IsEnabled || !ButtonOf("CopySelection").IsEnabled)
                throw new Exception("选择文件夹后下载和复制命令未启用");
            foreach (bool dark in new[] { false, true })
            {
                ClientTheme.Apply(dark, false, false);
                await FlushAsync(window);
                if (Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW") is { Length: > 0 } folder)
                {
                    var content = (FrameworkElement)window.Content;
                    var bitmap = new RenderTargetBitmap(2080, 1360, 156, 156, PixelFormats.Pbgra32);
                    bitmap.Render(content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(folder, dark ? "dark.png" : "light.png"));
                    encoder.Save(output);
                }
            }
            Click("SettingsButton");
            await FlushAsync(window);
            var settings = (Popup)window.FindName("SettingsPopup");
            if (!settings.IsOpen || settings.Placement != PlacementMode.Top || !ButtonOf("LogsButton").IsVisible ||
                !ButtonOf("ClassicButton").IsVisible || !ButtonOf("ThemeButton").IsVisible || !ButtonOf("CheckUpdatesButton").IsEnabled)
                throw new Exception("底部设置应向上展开并保留主题、日志与更新入口");
            if (Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW") is { Length: > 0 } preview)
            {
                var surface = (FrameworkElement)settings.Child;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * 2),
                    (int)Math.Ceiling(surface.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create(Path.Combine(preview, "settings-dark.png"));
                encoder.Save(output);
            }
            settings.IsOpen = false;
            await FlushAsync(window);
            Console.WriteLine("通过：快速访问折叠、设置弹层与连接时更新入口");
            await CheckFilesThemeAsync(window);
            window.Width = 1000;
            window.Height = 600;
            ((ColumnDefinition)browser.FindName("SidebarColumn")).Width = new GridLength(300);
            await FlushAsync(window);
            var actions = (StackPanel)window.FindName("WindowActions");
            var files = (StackPanel)browser.FindName("FileCommands");
            if (files.DesiredSize.Width + actions.DesiredSize.Width > commands.ActualWidth - 16)
                throw new Exception("最小窗口下工具栏发生重叠");
            var tabStrip = (StackPanel)window.FindName("ServerTabs");
            var tabView = (FrameworkElement)tabStrip.Children[0];
            var tabMenu = tabView.ContextMenu ?? throw new Exception("服务器标签缺少右键菜单");
            tabMenu.PlacementTarget = tabView;
            tabMenu.IsOpen = true;
            await FlushAsync(window);
            var disconnect = tabMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "断开"));
            if (!disconnect.IsEnabled) throw new Exception("在线标签的断开菜单应可用");
            disconnect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            tabMenu.IsOpen = false;
            await WaitFor(() => grid.Items.Count == 0 && ((TextBlock)window.FindName("StatusText")).Text == "已断开连接");
            if (ButtonOf("HistoryBack").IsEnabled || tabStrip.Children.Count != 1)
                throw new Exception("断开后未清理列表、历史或误删标签");
            await FlushAsync(window);
            CheckCaptionHitTests(window);
            window.Opacity = 0;
            Click("MaximizeButton");
            await WaitFor(() => window.WindowState == WindowState.Maximized);
            Click("MaximizeButton");
            await WaitFor(() => window.WindowState == WindowState.Normal);
        }
        finally
        {
            window.Close();
            ClientTheme.Apply(initial, false, false);
        }
        Console.WriteLine("通过：Files 单页外壳、空引导、加号弹层、标签、侧栏、连接、前进后退、选择命令、窄窗、断开、标题栏命中及最大化还原");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private static void CheckCaptionHitTests(Window window)
    {
        const uint hitTest = 0x0084;
        const int client = 1, caption = 2, leftEdge = 10;
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        void Expect(FrameworkElement source, double x, double y, int expected)
        {
            Point screen = source.PointToScreen(new Point(x, y));
            int coords = ((int)screen.X & 0xffff) | ((int)screen.Y << 16);
            var actual = SendMessage(handle, hitTest, 0, coords);
            if (actual != expected)
                throw new Exception($"窗口命中异常 {source.Name} ({x},{y})，实际 {actual}，预期 {expected}");
        }
        Expect(window, 1, 200, leftEdge);
        Expect(window, 340, 22, caption);
        Expect((Button)window.FindName("MaximizeButton"), 22, 16, client);
        Expect((Button)window.FindName("SidebarToggle"), 16, 16, client);
    }

    private static async Task CheckFilesThemeAsync(Window window)
    {
        var browser = (FrameworkElement)window.FindName("Browser");
        var grid = (DataGrid)browser.FindName("FileGrid");
        var address = (TextBox)window.FindName("EndpointBox");
        var connect = (Button)window.FindName("ConnectButton");
        var tree = (TreeView)browser.FindName("FolderTree");
        var ngPanel = (FrameworkElement)browser.FindName("NgOverviewPanel");
        var date = (DatePicker)ngPanel.FindName("NgStartDate");
        date.SelectedDate ??= DateTime.Today;
        // 测试节点与固定根同处 Grid，按内容测量并避免撑满整个树视口。
        var item = new TreeViewItem { Header = "616", IsSelected = true, VerticalAlignment = VerticalAlignment.Top };
        tree.Items.Add(item);
        var oldWindow = new Window { Width = 220, Height = 120, Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false };
        var oldButton = new Button { Content = "旧窗口", VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        oldWindow.Content = oldButton;
        oldWindow.Show();
        bool initial = ClientTheme.IsDark;
        try
        {
            foreach (bool dark in new[] { false, true, false })
            {
                ClientTheme.Apply(dark, persist: false, animate: false);
                window.UpdateLayout();
                oldWindow.UpdateLayout();
                var chooserPopup = (Popup)window.FindName("ServerChooserPopup");
                if (!chooserPopup.IsOpen)
                {
                    ((Button)window.FindName("AddServerTabButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                }
                bool contrast = SystemParameters.HighContrast;
                Color Token(string key, string darkColor, string lightColor) =>
                    contrast ? ((SolidColorBrush)window.FindResource(key)).Color
                        : (Color)ColorConverter.ConvertFromString(dark ? darkColor : lightColor);
                var expected = Token("SurfaceBrush", "#1B1B1D", "#FFFFFF");
                var oldSurface = (Color)ColorConverter.ConvertFromString(dark ? "#24282D" : "#FFFFFF");
                var oldCanvas = (Color)ColorConverter.ConvertFromString(dark ? "#1B1E22" : "#F4F6F8");
                var ink = Token("InkBrush", "#F3F3F3", "#202428");
                var muted = Token("MutedBrush", "#BDBDBD", "#59636D");
                var line = Token("LineBrush", "#3A3A3D", "#E2E7EB");
                var accent = Token("AccentBrush", "#60CDFF", "#0067C0");
                var accentText = Token("AccentTextBrush", "#122333", "#FFFFFF");
                if (!contrast)
                {
                    if (!dark)
                    {
                        CheckColor((Brush)window.FindResource("TabStripBrush"), Color.FromRgb(220, 229, 238), "冷灰标题带");
                        CheckColor((Brush)window.FindResource("PaneBrush"), Color.FromRgb(246, 249, 252), "浅灰侧栏");
                    }
                    CheckColor(grid.Background, expected, "文件列表背景");
                    CheckColor(address.Background, expected, "地址框背景");
                    if (Application.Current.FindResource("SurfaceBrush") is not SolidColorBrush appSurface || appSurface.Color != oldSurface)
                        throw new Exception("Files 主窗不应改写应用级主题资源");
                    CheckColor(oldWindow.Background, oldCanvas, "旧窗口背景");
                    CheckColor(oldButton.Background, oldSurface, "旧窗口按钮背景");
                    CheckColor(connect.Background, accent, "连接按钮背景");
                }
                if (oldButton.ActualHeight >= 30 || oldButton.FontSize != 12 || oldWindow.FontSize != 12)
                    throw new Exception($"其他窗口不应继承 Files 控件样式：高 {oldButton.ActualHeight} 字号 {oldButton.FontSize}/{oldWindow.FontSize}");
                if (grid.RowHeight != 30 || grid.ColumnHeaderHeight != 34 || grid.FontSize != 12 ||
                    address.ActualHeight < 32 || connect.ActualHeight < 32 || Math.Abs(item.ActualHeight - 28) > 1 ||
                    connect.FontSize != 12)
                    throw new Exception($"Files 尺寸不符：行 {grid.RowHeight} 表头 {grid.ColumnHeaderHeight} 字号 {grid.FontSize}/{connect.FontSize} 输入 {address.ActualHeight} 连接 {connect.ActualHeight} 目录 {item.ActualHeight}");
                if (address.FontSize != 12 || address.FontFamily.Source.Length == 0)
                    throw new Exception($"地址输入未应用 Files 字号：{address.FontSize}");
                var bar = item.Template.FindName("SelectionMark", item) as Border;
                if (bar?.Visibility != Visibility.Visible) throw new Exception("目录选中标记未显示");
                var itemBorder = item.Template.FindName("Bd", item) as Border;
                if (itemBorder is null || itemBorder.MinHeight != 28 || itemBorder.BorderThickness != new Thickness(1))
                    throw new Exception("目录节点未应用 Files 行高和细边框");
                if (!contrast)
                {
                    CheckColor(bar.Background, accent, "目录选中条");
                    CheckColor(itemBorder.Background, expected, "目录选中底");
                    CheckColor(itemBorder.BorderBrush, line, "目录选中边框");
                    CheckColor(item.Foreground, ink, "目录文字");
                }
                connect.IsEnabled = false;
                window.UpdateLayout();
                if (Math.Abs(connect.Opacity - 0.5) > 0.01) throw new Exception("禁用按钮未淡化");
                connect.IsEnabled = true;
                window.UpdateLayout();
                if (chooserPopup.IsOpen) { chooserPopup.IsOpen = false; await FlushAsync(window); }
                await CheckFilesPopupsAsync(window, browser, item, expected, muted, line, accent, accentText);
            }
        }
        finally
        {
            connect.IsEnabled = true;
            tree.Items.Remove(item);
            if (oldWindow.IsVisible) oldWindow.Close();
            if (window.FindName("ServerChooserPopup") is Popup { IsOpen: true } openChooser) openChooser.IsOpen = false;
            ClientTheme.Apply(initial, persist: false, animate: false);
        }
        Console.WriteLine("通过：Files 主窗资源隔离、明暗往返、旧窗口保持原主题、目录选中及控件尺寸/禁用态");
    }

    private static async Task CheckFilesPopupsAsync(Window window, FrameworkElement browser, TreeViewItem item,
        Color surface, Color muted, Color line, Color accent, Color accentText)
    {
        var panel = (FrameworkElement)browser.FindName("NgOverviewPanel");
        var date = (DatePicker)panel.FindName("NgStartDate");
        var menu = new ContextMenu { PlacementTarget = item };
        var command = new MenuItem { Header = "复制", IsEnabled = false };
        menu.Items.Add(command);
        item.ContextMenu = menu;
        try
        {
            menu.IsOpen = true;
            menu.UpdateLayout();
            CheckColor(menu.Background, surface, "右键菜单背景");
            if (command.ActualHeight < 32 || command.FontSize != 12 || Math.Abs(command.Opacity - 0.5) > 0.01)
                throw new Exception($"右键菜单未应用 Files 尺寸或禁用态：高 {command.ActualHeight} 字号 {command.FontSize} 透明度 {command.Opacity}");
            menu.IsOpen = false;
            panel.Visibility = Visibility.Visible;
            window.UpdateLayout();
            date.IsDropDownOpen = true;
            var popup = (Popup)date.Template.FindName("PART_Popup", date);
            if (!date.IsDropDownOpen || popup.Child is not Calendar calendar)
                throw new Exception("日期下拉应生成日历");
            // 等待 DatePicker 的打开事件完成（其完成时会把日历切回月视图），再做视图切换断言。
            await FlushAsync(window);
            calendar.UpdateLayout();
            if (calendar.Style is null || !ReferenceEquals(calendar.Style, date.CalendarStyle))
                throw new Exception("日历未使用 Files 样式");
            CheckColor(calendar.Background, surface, "日历背景");
            calendar.ApplyTemplate();
            var part = calendar.Template.FindName("PART_CalendarItem", calendar) as CalendarItem
                ?? throw new Exception("日历未生成内容");
            part.ApplyTemplate();
            part.UpdateLayout();
            var chrome = part.Template.FindName("CalendarChrome", part) as Border
                ?? throw new Exception("日历缺少面板外框");
            CheckColor(chrome.Background, surface, "日历面板");
            CheckColor(chrome.BorderBrush, line, "日历边框");
            if (chrome.CornerRadius.TopLeft != 8) throw new Exception("日历面板圆角不符");
            var month = part.Template.FindName("PART_MonthView", part) as Grid;
            var year = part.Template.FindName("PART_YearView", part) as Grid;
            var days = month?.Children.OfType<CalendarDayButton>().ToArray() ?? [];
            var months = year?.Children.OfType<CalendarButton>().ToArray() ?? [];
            if (month is null || year is null || days.Length != 42 || month.Children.Count != 49 || months.Length != 12 ||
                month.Visibility != Visibility.Visible || year.Visibility != Visibility.Hidden)
                throw new Exception($"月视图初始状态不符：月格={days.Length} 月子项={month?.Children.Count} 月={month?.Visibility} 年格={months.Length} 年={year?.Visibility}");
            var title = month.Children.OfType<TextBlock>().FirstOrDefault()
                ?? throw new Exception("日历缺少星期标题");
            CheckColor(title.Foreground, muted, "日历星期标题");
            var selected = days.SingleOrDefault(day => day.IsSelected) ?? throw new Exception("日历缺少选中日期");
            CheckColor(selected.Background, accent, "日历选中底色");
            CheckColor(selected.Foreground, accentText, "日历选中文字");
            var today = days.FirstOrDefault(day => day.IsToday) ?? throw new Exception("日历缺少今日标记");
            CheckColor(today.BorderBrush, accent, "日历今日轮廓");
            if (today.BorderThickness != new Thickness(1) || days.Any(day => day.Height != 32 || day.MinWidth < 32))
                throw new Exception("日历日期格尺寸或今日线宽不符");
            var header = part.Template.FindName("PART_HeaderButton", part) as Button;
            if (header is null || header.Height != 32 || header.FontWeight != FontWeights.SemiBold)
                throw new Exception("日历标题按钮样式不符");
            calendar.DisplayMode = CalendarMode.Year;
            calendar.UpdateLayout();
            await FlushAsync(window);
            if (year.Visibility != Visibility.Visible || month.Visibility != Visibility.Hidden)
                throw new Exception($"年视图切换未隐藏月视图：月={month.Visibility} 年={year.Visibility} 模式={calendar.DisplayMode}");
            calendar.DisplayMode = CalendarMode.Month;
            calendar.UpdateLayout();
            await FlushAsync(window);
            if (month.Visibility != Visibility.Visible || year.Visibility != Visibility.Hidden)
                throw new Exception($"返回月视图后年视图未隐藏：月={month.Visibility} 年={year.Visibility} 模式={calendar.DisplayMode}");
            calendar.IsEnabled = false;
            calendar.UpdateLayout();
            await FlushAsync(window);
            var disabled = part.Template.FindName("PART_DisabledVisual", part) as Border
                ?? throw new Exception("日历缺少禁用遮罩");
            if (disabled.Visibility != Visibility.Visible) throw new Exception("日历禁用遮罩未显示");
            calendar.IsEnabled = true;
            calendar.UpdateLayout();
            await FlushAsync(window);
            if (disabled.Visibility != Visibility.Collapsed) throw new Exception("日历恢复启用后禁用遮罩未隐藏");
        }
        finally
        {
            date.IsDropDownOpen = false;
            panel.Visibility = Visibility.Collapsed;
            menu.IsOpen = false;
            item.ContextMenu = null;
        }
    }

    private static void CheckColor(Brush? brush, Color expected, string name)
    {
        if (brush is not SolidColorBrush fill || fill.Color != expected)
            throw new Exception($"{name}颜色不符：{(brush as SolidColorBrush)?.Color}，期望 {expected}");
    }

    private static Task FlushAsync(System.Windows.Threading.DispatcherObject target) =>
        target.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle).Task;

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
            ((System.Windows.Controls.TextBox)window.FindName("EndpointBox")).Text = $"127.0.0.1:{port}";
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

    private static async Task CheckClassicAsync(string temp)
    {
        string root = Path.Combine(temp, "classic");
        var project = Directory.CreateDirectory(Path.Combine(root, "RemoteFiles.Client"));
        await File.WriteAllTextAsync(Path.Combine(project.FullName, "RemoteFiles.Client.csproj"),
            "<Project><PropertyGroup><Version>2.4.0</Version></PropertyGroup></Project>");
        if (RemoteClient::RemoteFiles.Client.LocalReleaseBuilder.NextVersion(root, "2.3.0") != "2.4.0"
            || RemoteClient::RemoteFiles.Client.LocalReleaseBuilder.NextVersion(root, "2.4.0") != "2.4.1")
            throw new Exception("首次新版应建议 2.4.0，已发布后递增补丁号");
        string updates = Directory.CreateDirectory(Path.Combine(root, "updates")).FullName;
        string target = Directory.CreateDirectory(Path.Combine(root, "client")).FullName;
        var latest = Path.Combine(updates, "manifest.json");
        string json = System.Text.Json.JsonSerializer.Serialize(new
        {
            version = "2.5.0", file = "latest.zip", sha256 = new string('A', 64), notes = "新版"
        });
        await File.WriteAllTextAsync(latest, json);
        await File.WriteAllTextAsync(Path.Combine(updates, "latest.zip"), "latest");
        await using var server = new RemoteFileService(root) { UpdateDirectory = updates };
        server.Start(0);
        var client = new RemoteFileClient("127.0.0.1", server.Port);
        string package = Path.Combine(updates, ClassicClientRelease.FileName);
        string cache = Path.Combine(target, "Update", ClassicClientRelease.FileName);
        async Task RejectAsync(RemoteFileClient? endpoint)
        {
            string staging = Path.Combine(root, "rejected");
            try { await Update.PrepareClassicAsync(target, staging, endpoint, null, default); }
            catch (IOException) when (!Directory.Exists(staging)) { return; }
            throw new Exception("不能安装无效的经典版或借用最新版包");
        }
        await RejectAsync(client);
        await File.WriteAllTextAsync(package, "broken");
        await RejectAsync(client);
        await File.WriteAllTextAsync(cache, "broken");
        await RejectAsync(null);
        if (await File.ReadAllTextAsync(latest) != json || (await client.CheckUpdateAsync()).Version != "2.5.0")
            throw new Exception("经典版请求不得改变最新版清单");
        Console.WriteLine("通过：经典版缺包、损坏缓存、错误包和新版隔离");

        // 真实包保留在本地发布目录，普通 CI 不依赖历史二进制文件。
        if (Environment.GetEnvironmentVariable("FILETRANSFER_CLASSIC_ZIP") is not { Length: > 0 } zip) return;
        File.Copy(zip, package, true);
        await Update.PrepareClassicAsync(target, Path.Combine(root, "downloaded"), client, null, default);
        File.Delete(package);
        await Update.PrepareClassicAsync(target, Path.Combine(root, "offline"), null, null, default);
        if (await File.ReadAllTextAsync(latest) != json || (await client.CheckUpdateAsync()).Version != "2.5.0")
            throw new Exception("回退后必须仍能发现新版");
        await using (var file = File.OpenWrite(cache))
        {
            file.Position = 8;
            file.WriteByte(0x7F);
        }
        await RejectAsync(null);
        Console.WriteLine("通过：2.3.0 真实包回环下载、缓存修复、离线解压、程序集版本、同长度篡改拒绝与新版发现");
    }

    private static async Task CheckLongUpdateNotesAsync()
    {
        var type = ClientType("UpdateConfirmationWindow");
        bool original = ClientTheme.IsDark;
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
            foreach (bool dark in new[] { false, true, false })
            {
                ClientTheme.Apply(dark, persist: false, animate: false);
                await FlushAsync(dialog);
                var expected = SystemParameters.HighContrast ? SystemColors.WindowColor
                    : ((SolidColorBrush)dialog.FindResource("Files.CanvasBrush")).Color;
                if (dialog.Background is not SolidColorBrush canvas || canvas.Color != expected
                    || text.Background != dialog.FindResource("SurfaceBrush"))
                    throw new Exception("更新窗口或说明正文没有跟随独立窗口主题");
                ServerTabsChecks.CaptureStandalone(dialog, dark ? "update-dark.png" : "update.png");
            }
            Point position = accept.TranslatePoint(new Point(), dialog);
            if (!accept.IsVisible || position.Y < 0 || position.Y + accept.ActualHeight > dialog.ActualHeight)
                throw new Exception("更新确认按钮必须位于可见窗口内");
            text.ScrollToEnd(); dialog.UpdateLayout();
            if (accept.TranslatePoint(new Point(), dialog) != position) throw new Exception("滚动说明不应移动底部按钮");
            Console.WriteLine("通过：长更新说明固定窗口、内部滚动和按钮始终可见");
        }
        finally
        {
            dialog?.Close();
            owner.Close();
            ClientTheme.Apply(original, persist: false, animate: false);
        }
    }
}
