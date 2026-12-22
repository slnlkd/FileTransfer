extern alias RemoteClient;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Transfer.Core.Remote;
using AnnotationViewModel = RemoteClient::RemoteFiles.Desktop.AnnotationViewModel;
using Browser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;
using ImageViewer = RemoteClient::RemoteFiles.Desktop.ImageViewer;
using Preview = RemoteClient::RemoteFiles.Desktop.NgBatchPreview;

internal static class ServerTabsChecks
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    public static async Task RunAsync(string temp)
    {
        await CheckTabsNavigationAndPreviewAsync(temp);
        await CheckTabChromeAndLifecycleAsync(temp);
        await CheckBackgroundCloseAsync(temp);
    }

    private static object? Property(object target, string name) =>
        target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(target);

    private static IList Tabs(Window window) =>
        (IList)(window.GetType().GetField("tabs", Hidden)?.GetValue(window)
            ?? throw new Exception("窗口缺少服务器标签集合"));

    private static object? TabByAddress(Window window, string address) =>
        Tabs(window).Cast<object>().FirstOrDefault(tab => Equals(Property(tab, "Address"), address));

    private static Browser TabBrowser(object tab) =>
        (Browser)(Property(tab, "Browser") ?? throw new Exception("标签缺少浏览器"));

    private static CancellationToken TabLifetime(object tab)
    {
        var session = Property(tab, "Session") ?? throw new Exception("标签缺少会话");
        return (CancellationToken)(Property(session, "LifetimeToken") ?? throw new Exception("会话缺少生命周期令牌"));
    }

    private static int TabGeneration(object tab) => (int)(Property(tab, "Generation") ?? -1);
    private static string TabStatus(object tab) => Property(tab, "Status")?.ToString() ?? "";
    private static string TabShortName(object tab) => Property(tab, "ShortName")?.ToString() ?? "";

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static Button? ButtonByContent(DependencyObject root, string content) =>
        Descendants<Button>(root).FirstOrDefault(button => Equals(button.Content, content));

    private static async Task FlushAsync(DispatcherObject target) =>
        await target.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    private static async Task WaitAsync(Func<bool> ready, string message, int milliseconds = 8000)
    {
        for (int i = 0; i < milliseconds / 20 && !ready(); i++) await Task.Delay(20);
        if (!ready()) throw new TimeoutException(message);
    }

    private static async Task WaitForTabStatus(Window window, string address, string status, int milliseconds = 8000)
    {
        await WaitAsync(() => TabByAddress(window, address) is { } tab && TabStatus(tab) == status,
            $"等待标签 {address} 进入 {status} 超时，当前 {(TabByAddress(window, address) is { } tab ? TabStatus(tab) : "(无标签)")}", milliseconds);
    }

    private static async Task<Button> WaitForCloseButton(Window window, string address)
    {
        Button? result = null;
        await WaitAsync(() =>
        {
            result = Descendants<Button>((DependencyObject)window.FindName("ServerTabs"))
                .FirstOrDefault(button => AutomationProperties.GetName(button) == "关闭服务器 " + address);
            return result is not null;
        }, "未找到标签关闭按钮 " + address);
        return result!;
    }

    private static void CheckTabCorners(Window window, int index)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var tab = (FrameworkElement)((StackPanel)window.FindName("ServerTabs")).Children[index];
        var origin = tab.TranslatePoint(new Point(), content);
        double bottom = origin.Y + tab.ActualHeight;
        // 放大实际标题带取样，连同 ScrollViewer 的裁切一起验证。
        const int scale = 4;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * scale),
            (int)Math.Ceiling((bottom + 3) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(content);
        int Pixel(double x, double y)
        {
            int[] pixel = new int[1];
            bitmap.CopyPixels(new Int32Rect((int)(x * scale), (int)(y * scale), 1, 1), pixel, 4, 0);
            return pixel[0];
        }
        int canvas = Pixel(origin.X + 6, bottom + 2);
        int strip = Pixel(origin.X + 6, origin.Y - 3);
        foreach (int side in new[] { -1, 1 })
        {
            double edge = side < 0 ? origin.X : origin.X + tab.ActualWidth;
            if (canvas == strip || Pixel(edge - side, origin.Y + 1) != strip ||
                Pixel(edge - side, bottom - 2) != canvas || Pixel(edge + side, bottom - 0.5) != canvas ||
                Pixel(edge + side, bottom - 3) != strip)
                throw new Exception($"活动标签 {index} 的上圆角或底部外弧异常，方向 {side}");
        }
    }

    internal static void CaptureStandalone(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("FILETRANSFER_WINDOW_PREVIEW") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        CaptureWindow(window, folder, name, includeBackground: true);
    }

    private static void CaptureWindow(Window window, string folder, string name, bool includeBackground = false)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)(includeBackground ? VisualTreeHelper.GetChild(window, 0) : window.Content);
        int width = (int)Math.Ceiling(content.ActualWidth * 1.625);
        int height = (int)Math.Ceiling(content.ActualHeight * 1.625);
        var bitmap = new RenderTargetBitmap(width, height, 156, 156, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, name));
        encoder.Save(output);
    }

    private static void CapturePopup(FrameworkElement surface, string folder, string name)
    {
        surface.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * 1.625),
            (int)Math.Ceiling(surface.ActualHeight * 1.625), 156, 156, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, name));
        encoder.Save(output);
    }

    private static void OpenChooser(Window window)
    {
        if (window.FindName("ServerChooserPopup") is Popup { IsOpen: true }) return;
        ((Button)window.FindName("AddServerTabButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task ConnectThroughChooserAsync(Window window, string address, Func<bool>? loaded = null)
    {
        OpenChooser(window);
        await FlushAsync(window);
        ((TextBox)window.FindName("EndpointBox")).Text = address;
        ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForTabStatus(window, address, "Online");
        await WaitAsync(() => window.FindName("Browser") is Browser browser && !browser.IsBusy && browser.IsEnabled
            && (loaded?.Invoke() ?? true), "等待标签浏览器就绪超时：" + address);
        await FlushAsync(window);
    }

    private static byte[] SamplePng(int gray)
    {
        byte[] pixels = new byte[32 * 32];
        Array.Fill(pixels, (byte)gray);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Gray8, null, pixels, 32)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static (string Host, int Port) Endpoint(Browser browser)
    {
        var client = (RemoteFileClient?)typeof(Browser).GetField("client", Hidden)?.GetValue(browser);
        return client is null ? ("", 0) : (client.Host, client.Port);
    }

    private static byte GetImagePixel(ImageViewer viewer)
    {
        var image = (Image)typeof(ImageViewer).GetField("image", Hidden)!.GetValue(viewer)!;
        var bitmap = (BitmapSource)(image.Source ?? throw new Exception("图片尚未加载"));
        byte[] pixel = new byte[(bitmap.Format.BitsPerPixel + 7) / 8];
        bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, pixel.Length, 0);
        return pixel[0];
    }

    private static string PixelString(ImageViewer viewer)
    {
        var image = (Image)typeof(ImageViewer).GetField("image", Hidden)!.GetValue(viewer)!;
        var bitmap = (BitmapSource)(image.Source ?? throw new Exception("图片尚未加载"));
        int stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
        byte[] pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        return Convert.ToHexString(pixels);
    }

    private static void SetKeyboard(byte[] original, bool control, bool shift = false)
    {
        var keys = (byte[])original.Clone();
        if (control) keys[0x11] = keys[0xA2] = keys[0xA3] = 0x80;
        if (shift) keys[0x10] = keys[0xA0] = keys[0xA1] = 0x80;
        if (!SetKeyboardState(keys)) throw new Exception("无法设置测试线程键盘状态");
    }

    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

    private static async Task CheckTabsNavigationAndPreviewAsync(string temp)
    {
        string baseRoot = Path.Combine(temp, "f4-tabs-nav");
        DateTime day = DateTime.Today.AddDays(-1);
        string dateName = day.ToString("yyyyMMdd");
        string batchPath = $"A601/{dateName}/182_3";
        string imagePath = batchPath + "/image.png";
        string folderPath = Path.Combine(baseRoot, "server");
        var services = new List<RemoteFileService>();
        var roots = new List<string>();
        try
        {
            for (int i = 0; i < 3; i++)
            {
                string root = Path.Combine(baseRoot, "s" + i);
                roots.Add(root);
                string batchDir = Path.Combine(root, batchPath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(batchDir);
                await File.WriteAllBytesAsync(Path.Combine(batchDir, "image.png"), SamplePng(30 + i * 80));
                await File.WriteAllBytesAsync(Path.Combine(batchDir, "second.png"), SamplePng(60 + i * 50));
                var repository = new JsonAnnotationRepository(Path.Combine(baseRoot, $"annotations-{i}.json"));
                // 仅第二个服务端预置预览记录，第一个服务端应走首次提交。
                if (i == 1)
                    await repository.SaveAsync(new RemoteAnnotation(batchPath, "A601", "616", day, "182_3",
                        "测试", "方案", "标注", "tester", DateTime.UtcNow, "image.png"));
                var service = new RemoteFileService(root, repository)
                {
                    ListFilter = (_, _, entries) => Task.FromResult(new RemoteFilterResult(entries)),
                    NgBatchQuery = (_, _, _, _) => Task.FromResult<RemoteBatchKey[]>([new RemoteBatchKey(day, "182_3")])
                };
                service.Start(0);
                services.Add(service);
            }
            var hosts = new[] { "127.0.0.101", "127.0.0.102", "127.0.0.103" };
            var addresses = Enumerable.Range(0, 3).Select(i => $"{hosts[i]}:{services[i].Port}").ToArray();
            var window = new ClientWindow(Path.Combine(baseRoot, "window.json"))
            {
                Width = 1280, Height = 837, Left = -12000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            string? folder = Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW");
            bool initial = RemoteClient::Transfer.Desktop.ThemeManager.IsDark;
            try
            {
                window.Show();
                await FlushAsync(window);
                if (folder is { Length: > 0 }) CaptureWindow(window, folder, "empty.png");
                await ConnectThroughChooserAsync(window, addresses[0]);
                object tab1 = TabByAddress(window, addresses[0])!;
                CheckTabCorners(window, 0);
                if (folder is { Length: > 0 })
                {
                    CaptureWindow(window, folder, "one-light.png");
                    RemoteClient::Transfer.Desktop.ThemeManager.Apply(true, false, false);
                    await FlushAsync(window);
                    CaptureWindow(window, folder, "one-dark.png");
                    RemoteClient::Transfer.Desktop.ThemeManager.Apply(false, false, false);
                    await FlushAsync(window);
                }
                await ConnectThroughChooserAsync(window, addresses[1]);
                await ConnectThroughChooserAsync(window, addresses[2]);
                if (Tabs(window).Count != 3) throw new Exception("三个服务端应生成三个标签");
                object tab2 = TabByAddress(window, addresses[1])!;
                object tab3 = TabByAddress(window, addresses[2])!;

                // 1) 同一相对路径、不同服务端内容：查看器标题与像素都应来自各自标签。
                var imageEntry = new RemoteEntry("image.png", imagePath, false, 200, default, default);
                var browser1 = TabBrowser(tab1);
                var browser2 = TabBrowser(tab2);
                Task ImageReady(ImageViewer viewer) => WaitAsync(() =>
                    (((Image)typeof(ImageViewer).GetField("image", Hidden)!.GetValue(viewer)!).Source) is not null,
                    "查看器图片未加载");
                await browser1.OpenAsync(imageEntry);
                var viewer1 = window.OwnedWindows.OfType<ImageViewer>().Single();
                await ImageReady(viewer1);
                if (!viewer1.Title.Contains(addresses[0]) || viewer1.Title.Contains(addresses[1]))
                    throw new Exception("图片查看器标题未标识来源服务器：" + viewer1.Title);
                string pixels1 = PixelString(viewer1);
                viewer1.Close();
                await FlushAsync(window);
                await browser2.OpenAsync(imageEntry);
                var viewer2 = window.OwnedWindows.OfType<ImageViewer>().Single();
                await ImageReady(viewer2);
                if (!viewer2.Title.Contains(addresses[1]) || PixelString(viewer2) == pixels1)
                    throw new Exception("不同服务端同路径图片应保持内容隔离，且窗口显示对应服务器");
                viewer2.Close();
                await FlushAsync(window);

                // 2) 标签间导航、选择与 NG 明细预览状态独立；隐藏页释放预览，恢复时按身份重取。
                ((Button)window.FindName("SidebarToggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var tabViews = ((StackPanel)window.FindName("ServerTabs")).Children.Cast<FrameworkElement>().ToArray();
                Button SelectButton(FrameworkElement view) =>
                    Descendants<Button>(view).First(button => AutomationProperties.GetName(button).StartsWith("服务器 "));
                SelectButton(tabViews[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), browser1) || !browser1.IsVisible)
                    throw new Exception("点击标签未切回对应浏览器");
                var grid1 = (DataGrid)browser1.FindName("FileGrid");
                await browser1.OpenAsync(grid1.Items.Cast<RemoteEntry>().Single(entry => entry.Name == "A601"));
                await FlushAsync(window);
                grid1.SelectedItem = grid1.Items.Cast<RemoteEntry>().Single(entry => entry.Name == dateName);
                string tab1Selection = ((RemoteEntry)grid1.SelectedItem).Name;
                string tab1Page = browser1.PageTitle;

                SelectButton(tabViews[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                ((Button)browser2.FindName("NgShortcut")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var overview = (FrameworkElement)browser2.FindName("NgOverviewPanel");
                await WaitAsync(() => overview.IsVisible && browser2.Overview.Model.Rows.Count == 1, "服务端 2 NG 总览未加载");
                var viewMode = (Button)overview.FindName("ViewMode");
                viewMode.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                var dayGroup = Descendants<Expander>(overview).Single();
                dayGroup.IsExpanded = true;
                await FlushAsync(window);
                var row = Descendants<Button>(overview).First(button => button.DataContext is RemoteNgBatch batch && batch.Name == "182_3");
                row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var gallery = (Border)overview.FindName("Gallery");
                var previewImage = (Image)overview.FindName("PreviewImage");
                var metaImage = (TextBlock)overview.FindName("MetaImage");
                var metaCategory = (TextBlock)overview.FindName("MetaCategory");
                var metaNote = (TextBlock)overview.FindName("MetaNote");
                await WaitAsync(() => gallery.IsVisible && previewImage.Source is not null
                    && metaImage.Text == "image.png" && metaCategory.Text == "测试" && metaNote.Text == "标注",
                    "服务端 2 预览未加载");
                var previewField = overview.GetType().GetField("preview", Hidden)!;
                var firstPreview = (Preview?)previewField.GetValue(overview)
                    ?? throw new Exception("服务端 2 未创建单图预览");
                if (previewImage.Source is null || firstPreview.Reads < 1)
                    throw new Exception("服务端 2 预览未显示可见图片");
                int firstReads = firstPreview.Reads;

                SelectButton(tabViews[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), TabBrowser(tab3)) || browser2.IsVisible)
                    throw new Exception("切换到第三个标签失败");
                if (!firstPreview.Token.IsCancellationRequested || previewImage.Source is not null
                    || !string.IsNullOrEmpty(metaImage.Text))
                    throw new Exception("隐藏标签未停止预览并释放图片");

                SelectButton(tabViews[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                await WaitAsync(() => previewImage.Source is not null && metaImage.Text == "image.png"
                    && metaCategory.Text == "测试" && metaNote.Text == "标注", "恢复标签后未重取预览");
                var restoredPreview = (Preview?)previewField.GetValue(overview)
                    ?? throw new Exception("恢复标签后未重建单图预览");
                if (ReferenceEquals(restoredPreview, firstPreview) || restoredPreview.Reads < 1)
                    throw new Exception("恢复标签应重建当前会话预览");
                if (firstReads > 8) throw new Exception("预览读取次数异常");

                SelectButton(tabViews[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (browser1.PageTitle != tab1Page || grid1.SelectedItem is not RemoteEntry selected || selected.Name != tab1Selection)
                    throw new Exception("切回标签后目录或选择状态丢失");

                // 3) 标注写绑定到来源标签，即使活动页已切到其他服务器。
                string sessionField = typeof(Browser).GetField("listFilter", Hidden)!.Name;
                typeof(Browser).GetMethod("SetLocalFilter", Hidden)!.Invoke(browser1, ["ng"]);
                await WaitAsync(() => !browser1.IsBusy, "服务端 1 NG 过滤未完成");
                var batchEntry = new RemoteEntry("182_3", batchPath, true, 0, default, default);
                await browser1.OpenAnnotationAsync(batchEntry);
                await WaitAsync(() => window.OwnedWindows.OfType<ImageViewer>().Any(viewer => viewer.AnnotationModel is not null),
                    "服务端 1 标注窗口未打开");
                var annotation1 = window.OwnedWindows.OfType<ImageViewer>().Single(viewer => viewer.AnnotationModel is not null);
                if (!annotation1.Title.Contains(addresses[0])) throw new Exception("标注窗口标题未显示来源服务器：" + annotation1.Title);
                var model1 = (AnnotationViewModel)annotation1.AnnotationModel!;
                model1.Category = "测试归类";
                model1.Plan = "测试方案";
                model1.Operator = "操作员甲";
                model1.Note = "来自服务端 101";
                SelectButton(tabViews[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), browser2)) throw new Exception("标注提交前切页失败");
                var submit = ButtonByContent(annotation1, "提交标注") ?? throw new Exception("缺少提交标注按钮");
                await WaitAsync(() => submit.IsEnabled, "标注表单未就绪");
                submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitAsync(() => !annotation1.IsVisible, "标注提交后未关闭");
                await FlushAsync(window);
                var history1 = await new RemoteFileClient(hosts[0], services[0].Port).GetAnnotationHistoryAsync(batchPath);
                var history2 = await new RemoteFileClient(hosts[1], services[1].Port).GetAnnotationHistoryAsync(batchPath);
                if (history1.Length != 1 || history1.Single().Note != "来自服务端 101" || history2.Length != 1 || history2.Single().Note != "标注")
                    throw new Exception("切页后的标注写入未绑定来源标签，或写到了当前活动服务端");

                // 4) 连接代次失效时旧表单禁用并拒绝回调（直接取消该标签会话以模拟断线）。
                SelectButton(tabViews[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                var secondEntry = new RemoteEntry("second.png", batchPath + "/second.png", false, 200, default, default);
                await browser1.OpenAnnotationAsync(secondEntry);
                await WaitAsync(() => window.OwnedWindows.OfType<ImageViewer>().Any(viewer => viewer.AnnotationModel is not null),
                    "第二个标注窗口未打开");
                var annotation2 = window.OwnedWindows.OfType<ImageViewer>().Single(viewer => viewer.AnnotationModel is not null);
                var model2 = (AnnotationViewModel)annotation2.AnnotationModel!;
                model2.Category = "测试归类";
                model2.Plan = "测试方案";
                model2.Operator = "操作员甲";
                await WaitAsync(() => (ButtonByContent(annotation2, "提交标注") ?? throw new Exception("缺少提交按钮")).IsEnabled, "旧表单未就绪");
                var session = Property(tab1, "Session")!;
                session.GetType().GetMethod("Disconnect")!.Invoke(session, null);
                await WaitAsync(() => model2.IsConnectionLost, "断线后旧标注表单未进入失效状态");
                await FlushAsync(annotation2);
                if ((ButtonByContent(annotation2, "提交标注") ?? throw new Exception("缺少提交按钮")).IsEnabled)
                    throw new Exception("断线后旧表单提交按钮仍可用");
                model2.DiscardDraft();
                annotation2.Close();
                await FlushAsync(window);
                Console.WriteLine("通过：三服务器标签导航状态隔离、同路径内容隔离、隐藏预览释放、标注来源锁定与断线禁用");
            }
            finally
            {
                if (window.IsVisible) window.Close();
                RemoteClient::Transfer.Desktop.ThemeManager.Apply(initial, false, false);
            }
        }
        finally
        {
            foreach (var service in services) await service.DisposeAsync();
        }
    }

    private static async Task CheckTabChromeAndLifecycleAsync(string temp)
    {
        string baseRoot = Path.Combine(temp, "f4-tabs-chrome");
        var services = new List<RemoteFileService>();
        var roots = new List<string>();
        try
        {
            for (int i = 0; i < 4; i++)
            {
                string root = Path.Combine(baseRoot, "s" + i);
                roots.Add(root);
                Directory.CreateDirectory(Path.Combine(root, "data"));
                await File.WriteAllTextAsync(Path.Combine(root, "data", $"f{i}.txt"), "data" + i);
                var repository = new JsonAnnotationRepository(Path.Combine(baseRoot, $"a-{i}.json"));
                var service = new RemoteFileService(root, repository);
                service.Start(0);
                services.Add(service);
            }
            string[] hosts = ["127.0.0.101", "127.0.0.102", "127.0.0.103", "127.0.0.104"];
            string[] addresses = Enumerable.Range(0, 4).Select(i => $"{hosts[i]}:{services[i].Port}").ToArray();
            var window = new ClientWindow(Path.Combine(baseRoot, "window.json"))
            {
                Width = 1280, Height = 837, Left = -12000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            string? folder = Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW");
            bool initial = RemoteClient::Transfer.Desktop.ThemeManager.IsDark;
            byte[] originalKeys = new byte[256];
            GetKeyboardState(originalKeys);
            try
            {
                window.Show();
                await FlushAsync(window);
                var addButton = (Button)window.FindName("AddServerTabButton");
                if (((FrameworkElement)window.FindName("EmptyGuide")).Visibility != Visibility.Visible
                    || window.FindName("Browser") is not null || !addButton.IsVisible)
                    throw new Exception("无标签时应显示加号和简短连接引导");
                if (System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(addButton) is false)
                    throw new Exception("加号入口必须可点击而不是拖拽区域");

                // 加号弹层、就地校验、键盘与选择同步。
                addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                var chooser = (Popup)window.FindName("ServerChooserPopup");
                var list = (ListBox)window.FindName("ServerChooserList");
                var endpointBox = (TextBox)window.FindName("EndpointBox");
                var error = (TextBlock)window.FindName("ConnectionErrorText");
                if (!chooser.IsOpen || list.Items.Count < 3 || ((Button)window.FindName("ConnectButton")).Content as string != "连接并打开")
                    throw new Exception("服务器选择弹层未包含完整入口或主按钮");
                if (folder is { Length: > 0 } && window.FindName("ServerChooserSurface") is FrameworkElement surface)
                    CapturePopup(surface, folder, "chooser.png");
                endpointBox.Text = "127.0.0.1:65536";
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (error.Visibility != Visibility.Visible || !error.Text.Contains("65535") || Tabs(window).Count != 0)
                    throw new Exception("非法地址应就地提示且不创建标签");
                if (window.FindName("StatusText") is TextBlock statusInvalid && !statusInvalid.Text.Contains("65535"))
                    throw new Exception("非法地址未同步状态栏提示");

                // Esc 返回加号；Ctrl+T 打开；列表选择同步输入框。
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                if (chooser.IsOpen) throw new Exception("Esc 未关闭服务器选择弹层");
                SetKeyboard(originalKeys, control: true);
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.T)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                SetKeyboard(originalKeys, control: false);
                if (!chooser.IsOpen) throw new Exception("Ctrl+T 未打开服务器选择弹层");
                list.SelectedIndex = 1;
                if (endpointBox.Text != (string)((ListBoxItem)list.Items[1]).Tag!)
                    throw new Exception("选择服务器行未同步地址输入");
                string chosen = endpointBox.Text;
                endpointBox.Text = chosen + "x";
                if (list.SelectedIndex != -1) throw new Exception("手动修改地址后仍保留旧服务器勾选");
                endpointBox.Clear();
                if (list.SelectedItem != null) throw new Exception("清空地址仍保留旧选择");
                endpointBox.Text = chosen;
                if (list.SelectedIndex != 1) throw new Exception("重新输入已有地址没有恢复勾选");
                list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                if (chooser.IsOpen) throw new Exception("列表 Esc 未关闭弹层");

                // 在连接完成回调有机会运行之前打开第二个选择器，模拟连续添加两台服务器。
                OpenChooser(window);
                endpointBox.Text = addresses[0];
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                OpenChooser(window);
                endpointBox.Text = addresses[1];
                await WaitForTabStatus(window, addresses[0], "Online");
                await WaitAsync(() => TabBrowser(TabByAddress(window, addresses[0])!).IsEnabled, "等待第一台连接结束");
                await FlushAsync(window);
                if (!chooser.IsOpen || endpointBox.Text != addresses[1] || error.IsVisible)
                    throw new Exception("前一台连接完成覆盖了新地址或关闭了第二次打开的选择器");
                chooser.IsOpen = false;
                object tab1 = TabByAddress(window, addresses[0])!;
                if (Tabs(window).Count != 1 || TabShortName(tab1) != "101")
                    throw new Exception("首个标签短名或数量不符");
                var tabViews = ((StackPanel)window.FindName("ServerTabs")).Children.Cast<FrameworkElement>().ToArray();
                var select1 = Descendants<Button>(tabViews[0]).First(button => AutomationProperties.GetName(button).StartsWith("服务器 "));
                if (tabViews[0].ToolTip is not string tip || !tip.Contains(addresses[0])
                    || AutomationProperties.GetName(select1) is not { } name1
                    || !name1.Contains(addresses[0]) || !name1.Contains("已连接"))
                    throw new Exception("标签悬停或辅助名称缺少完整地址与状态");
                var close1 = Descendants<Button>(tabViews[0]).Single(button => AutomationProperties.GetName(button).StartsWith("关闭服务器 "));
                if (close1.ActualWidth < 32 || close1.ActualHeight < 32 || select1.FocusVisualStyle == null)
                    throw new Exception("关闭热区或标签焦点样式不符合 Files 规范");
                if (Math.Abs(tabViews[0].Width - 144) > 0.5 || (tabViews[0] as Border)?.Background != window.FindResource("CanvasBrush"))
                    throw new Exception("活动标签应使用 144 DIP 标准宽和导航连通的激活底色");

                await ConnectThroughChooserAsync(window, addresses[1]);
                await ConnectThroughChooserAsync(window, addresses[2]);
                if (Tabs(window).Count != 3) throw new Exception("三个服务端应并行打开三个标签");
                // 重复选择已打开地址只定位，不新增标签也不重连。
                object tab3 = TabByAddress(window, addresses[2])!;
                int generation3 = TabGeneration(tab3);
                OpenChooser(window);
                await FlushAsync(window);
                endpointBox.Text = addresses[2];
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (Tabs(window).Count != 3 || TabGeneration(TabByAddress(window, addresses[2])!) != generation3)
                    throw new Exception("重复打开已在线地址不应新增标签或重连");
                if (folder is { Length: > 0 })
                {
                    CaptureWindow(window, folder, "three-light.png");
                    RemoteClient::Transfer.Desktop.ThemeManager.Apply(true, false, false);
                    await FlushAsync(window);
                    CheckTabCorners(window, 2);
                    CaptureWindow(window, folder, "three-dark.png");
                    RemoteClient::Transfer.Desktop.ThemeManager.Apply(false, false, false);
                    await FlushAsync(window);
                }
                await ConnectThroughChooserAsync(window, addresses[3]);

                // 窄窗下尾号标签保持等宽。
                window.Width = 1000; window.Height = 600;
                await FlushAsync(window);
                window.UpdateLayout();
                var widths = ((StackPanel)window.FindName("ServerTabs")).Children.Cast<FrameworkElement>().Select(view => view.Width).ToArray();
                if (widths.Any(width => Math.Abs(width - widths[0]) > 0.1) || widths[0] > 144 || widths[0] < 120)
                    throw new Exception("窄窗标签未先等宽收窄：" + string.Join(",", widths)
                        + $" window={window.ActualWidth} host={((FrameworkElement)window.FindName("TabStripHost")).ActualWidth} scroll={((FrameworkElement)window.FindName("TabScroll")).ActualWidth}");
                CheckTabCorners(window, 3);
                if (folder is { Length: > 0 }) CaptureWindow(window, folder, "narrow.png");
                window.Width = 1280; window.Height = 837;
                await FlushAsync(window);

                // Ctrl+Tab / Ctrl+Shift+Tab 循环切换，一次快捷键只切换一次。
                var source = PresentationSource.FromVisual(window);
                SetKeyboard(originalKeys, control: true);
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                SetKeyboard(originalKeys, control: false);
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), TabBrowser(TabByAddress(window, addresses[0])!)))
                    throw new Exception("Ctrl+Tab 未循环到下一个标签");
                SetKeyboard(originalKeys, control: true, shift: true);
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                SetKeyboard(originalKeys, control: false);
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), TabBrowser(TabByAddress(window, addresses[3])!)))
                    throw new Exception("Ctrl+Shift+Tab 未反向切换标签");

                // 右键菜单：复制地址、断开、重连、关闭其他标签。
                object tab4 = TabByAddress(window, addresses[3])!;
                var view4 = (FrameworkElement)((StackPanel)window.FindName("ServerTabs")).Children[3];
                var menu4 = view4.ContextMenu ?? throw new Exception("标签缺少右键菜单");
                if (!menu4.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).SequenceEqual(
                    new[] { "重新连接", "断开", "复制地址", "关闭其他标签" }))
                    throw new Exception("标签右键菜单项不符合规范");
                Clipboard.Clear();
                menu4.PlacementTarget = view4; menu4.IsOpen = true;
                await FlushAsync(window);
                menu4.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "复制地址")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu4.IsOpen = false;
                await WaitAsync(() => Clipboard.GetText() == addresses[3], "标签菜单复制地址不正确");
                Clipboard.Clear();
                int beforeDisconnect = TabGeneration(tab4);
                menu4.IsOpen = true;
                await FlushAsync(window);
                var disconnect = menu4.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "断开"));
                if (!disconnect.IsEnabled) throw new Exception("在线标签断开项应可用");
                disconnect.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu4.IsOpen = false;
                await WaitForTabStatus(window, addresses[3], "Disconnected");
                if (TabGeneration(tab4) <= beforeDisconnect || TabBrowser(tab4).IsEnabled is false
                    || ((DataGrid)TabBrowser(tab4).FindName("FileGrid")).Items.Count != 0)
                    throw new Exception("断开标签后未取消旧代次并清空页面");
                if (folder is { Length: > 0 }) CaptureWindow(window, folder, "disconnected.png");
                int beforeReconnect = TabGeneration(tab4);
                menu4.IsOpen = true;
                await FlushAsync(window);
                menu4.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "重新连接")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu4.IsOpen = false;
                await WaitForTabStatus(window, addresses[3], "Online");
                if (TabGeneration(tab4) <= beforeReconnect || ((DataGrid)TabBrowser(tab4).FindName("FileGrid")).Items.Count == 0)
                    throw new Exception("重新连接只应更新该标签代次并恢复页面");
                if (Tabs(window).Count != 4) throw new Exception("断开/重连不应改变标签数量");

                // 关闭叉只关闭所属页；Ctrl+W 关闭当前页；关闭其他标签保留目标页。
                var close4 = await WaitForCloseButton(window, addresses[3]);
                var lifetime4 = TabLifetime(tab4);
                close4.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitAsync(() => Tabs(window).Count == 3 && TabByAddress(window, addresses[3]) is null,
                    "关闭叉未只关闭所属标签");
                await FlushAsync(window);
                if (!lifetime4.IsCancellationRequested) throw new Exception("关闭标签后未释放该标签会话");
                var view3 = (FrameworkElement)((StackPanel)window.FindName("ServerTabs")).Children[2];
                var menu3 = view3.ContextMenu ?? throw new Exception("第三个标签缺少菜单");
                menu3.PlacementTarget = view3; menu3.IsOpen = true;
                await FlushAsync(window);
                menu3.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "关闭其他标签")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu3.IsOpen = false;
                await WaitAsync(() => Tabs(window).Count == 1 && TabByAddress(window, addresses[2]) is not null,
                    "关闭其他标签未保留目标标签");
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), TabBrowser(TabByAddress(window, addresses[2])!)))
                    throw new Exception("关闭其他标签后未激活目标标签");

                // 失败保留可重试标签，不向后打开的选择弹层写错误。
                var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                probe.Start(); int freePort = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
                string retryAddress = $"127.0.0.105:{freePort}";
                OpenChooser(window);
                await FlushAsync(window);
                endpointBox.Text = retryAddress;
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                OpenChooser(window);
                endpointBox.Text = addresses[1];
                await WaitForTabStatus(window, retryAddress, "Failed");
                await FlushAsync(window);
                object retryTab = TabByAddress(window, retryAddress)!;
                if (!chooser.IsOpen || error.Visibility == Visibility.Visible || endpointBox.Text != addresses[1] ||
                    Property(retryTab, "Error") is not string failure || !failure.Contains("无法连接服务端") || Tabs(window).Count != 2)
                    throw new Exception($"失败应归属原标签，不应污染新打开的选择器 open={chooser.IsOpen}, error={error.Visibility}, draft={endpointBox.Text == addresses[1]}, saved={Property(retryTab, "Error") is string}, count={Tabs(window).Count}");
                chooser.IsOpen = false;
                Directory.CreateDirectory(Path.Combine(baseRoot, "retry-root"));
                var retryService = new RemoteFileService(Path.Combine(baseRoot, "retry-root"), new JsonAnnotationRepository(Path.Combine(baseRoot, "retry.json")));
                retryService.Start(freePort);
                services.Add(retryService);
                OpenChooser(window);
                endpointBox.Text = retryAddress;
                await FlushAsync(window);
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitForTabStatus(window, retryAddress, "Online");
                if (!ReferenceEquals(retryTab, TabByAddress(window, retryAddress)) || Tabs(window).Count != 2 || chooser.IsOpen)
                    throw new Exception("重试应复用失败标签并在成功后关闭弹层");

                // 连接中占位：同地址连点不重复；关闭连接中标签取消请求并清理。
                var stall = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, 0);
                stall.Start();
                int stallPort = ((System.Net.IPEndPoint)stall.LocalEndpoint).Port;
                var accepted = stall.AcceptTcpClientAsync();
                string stallAddress = $"127.0.0.106:{stallPort}";
                OpenChooser(window);
                await FlushAsync(window);
                endpointBox.Text = stallAddress;
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitForTabStatus(window, stallAddress, "Connecting");
                int connectingCount = Tabs(window).Count;
                ((Button)window.FindName("ConnectButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (Tabs(window).Count != connectingCount) throw new Exception("连接中重复点击不应创建重复标签");
                using var peer = await accepted.WaitAsync(TimeSpan.FromSeconds(3));
                using (var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                {
                    var request = await Transfer.Core.Wire.ReadAsync<RemoteRequest>(peer.GetStream(), readTimeout.Token);
                    if (request.Command != "hello") throw new Exception("连接中占位标签未发送握手请求：" + request.Command);
                }
                var closeStall = await WaitForCloseButton(window, stallAddress);
                closeStall.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitAsync(() => TabByAddress(window, stallAddress) is null, "关闭连接中标签失败");
                await FlushAsync(window);
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                {
                    if (await peer.GetStream().ReadAsync(new byte[1], timeout.Token) != 0)
                        throw new Exception("关闭连接中标签后网络请求应被取消");
                }
                stall.Stop();

                // 短名冲突补端口：同后缀不同主机地址。
                Directory.CreateDirectory(Path.Combine(baseRoot, "conflict-root"));
                var conflictService = new RemoteFileService(Path.Combine(baseRoot, "conflict-root"));
                conflictService.Start(0);
                services.Add(conflictService);
                string conflictAddress = $"127.0.0.103:{conflictService.Port}";
                await ConnectThroughChooserAsync(window, conflictAddress);
                var nameOriginal = TabShortName(TabByAddress(window, addresses[2])!);
                var nameConflict = TabShortName(TabByAddress(window, conflictAddress)!);
                if (nameOriginal != addresses[2] || nameConflict != conflictAddress)
                    throw new Exception($"标签应完整显示服务器地址：{nameOriginal} / {nameConflict}");

                // 关闭最后标签回到空连接引导。
                int remaining = Tabs(window).Count;
                while (remaining > 0)
                {
                    var view = (FrameworkElement)((StackPanel)window.FindName("ServerTabs")).Children[0];
                    var close = Descendants<Button>(view).First(button => AutomationProperties.GetName(button).StartsWith("关闭服务器 "));
                    close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    remaining--;
                    await WaitAsync(() => Tabs(window).Count == remaining, "关闭标签失败，剩余 " + remaining);
                }
                await WaitAsync(() => Tabs(window).Count == 0 && window.FindName("Browser") is null
                    && ((FrameworkElement)window.FindName("EmptyGuide")).Visibility == Visibility.Visible,
                    "关闭最后标签后未返回空连接引导");
                if (!addButton.IsVisible) throw new Exception("空状态仍应保留加号入口");
                Console.WriteLine("通过：服务器标签外观、加号弹层、快捷键、右键管理、失败重试、连接占位与关闭回退");
            }
            finally
            {
                SetKeyboardState(originalKeys);
                if (window.IsVisible) window.Close();
                RemoteClient::Transfer.Desktop.ThemeManager.Apply(initial, false, false);
            }
        }
        finally
        {
            foreach (var service in services) await service.DisposeAsync();
        }
    }

    private static async Task CheckBackgroundCloseAsync(string temp)
    {
        string baseRoot = Path.Combine(temp, "f4-background-close");
        var services = new List<RemoteFileService>();
        try
        {
            for (int i = 0; i < 2; i++)
            {
                string root = Path.Combine(baseRoot, "s" + i);
                Directory.CreateDirectory(root);
                await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "a");
                var repo = new JsonAnnotationRepository(Path.Combine(baseRoot, $"a-{i}.json"));
                var service = new RemoteFileService(root, repo);
                service.Start(0);
                services.Add(service);
            }
            string[] host = ["127.0.0.111", "127.0.0.112"];
            string[] address = Enumerable.Range(0, 2).Select(i => $"{host[i]}:{services[i].Port}").ToArray();
            var window = new ClientWindow(Path.Combine(baseRoot, "window.json"))
            {
                Width = 1280, Height = 837, Left = -12000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            try
            {
                window.Show();
                await FlushAsync(window);
                await ConnectThroughChooserAsync(window, address[0]);
                await ConnectThroughChooserAsync(window, address[1]);
                object tab1 = TabByAddress(window, address[0])!;
                object tab2 = TabByAddress(window, address[1])!;
                var browser1 = TabBrowser(tab1);
                var browser2 = TabBrowser(tab2);
                var execute = typeof(Browser).GetMethod("ExecuteAsync", Hidden, null,
                    [typeof(Func<CancellationToken, Task>), typeof(bool)], null) ?? throw new Exception("缺少可取消操作入口");
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool wasCanceled = false;
                Func<CancellationToken, Task> slow = async token =>
                {
                    try { await Task.Delay(Timeout.Infinite, token); }
                    catch (OperationCanceledException) { wasCanceled = true; throw; }
                };
                var slowTask = (Task)execute.Invoke(browser1, [slow, true])!;
                await WaitAsync(() => browser1.IsBusy, "后台操作未开始");
                // 切到另一标签，后台传输继续，状态栏不串页。
                var views = ((StackPanel)window.FindName("ServerTabs")).Children.Cast<FrameworkElement>().ToArray();
                Button Select(FrameworkElement view) =>
                    Descendants<Button>(view).First(button => AutomationProperties.GetName(button).StartsWith("服务器 "));
                Select(views[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), browser2) || !browser1.IsBusy)
                    throw new Exception("切换标签不应中断后台操作或改变所属页");
                if (((TextBlock)window.FindName("StatusText")).Text.Contains("正在处理"))
                    throw new Exception("后台页状态不应覆盖当前页状态栏");
                Select(views[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await FlushAsync(window);
                if (!ReferenceEquals(window.FindName("Browser"), browser1)) throw new Exception("切回忙页失败");

                // 取消关闭：保留标签、任务继续。
                var close1 = await WaitForCloseButton(window, address[0]);
                var reply = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(item => item.Title == "未完成的操作")
                        ?? throw new Exception("关闭忙碌标签应提示未完成操作");
                    if (ButtonByContent(dialog, "取消") is null) throw new Exception("确认框缺少取消"); dialog.DialogResult = false;
                }, DispatcherPriority.ApplicationIdle);
                close1.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await reply;
                await Task.Delay(80);
                if (TabByAddress(window, address[0]) is null || !browser1.IsBusy || wasCanceled)
                    throw new Exception("取消关闭不得丢失标签或取消后台操作");

                // 确认关闭：取消任务、释放会话、选择相邻页。
                var confirm = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(item => item.Title == "未完成的操作")
                        ?? throw new Exception("关闭忙碌标签应提示未完成操作");
                    (ButtonByContent(dialog, "确定") ?? throw new Exception("确认框缺少确定")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }, DispatcherPriority.ApplicationIdle);
                var lifetime1 = TabLifetime(tab1);
                close1.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await confirm;
                await WaitAsync(() => TabByAddress(window, address[0]) is null && !browser1.IsBusy, "确认关闭后未清理忙碌标签");
                await WaitAsync(() => slowTask.IsCompleted, "确认关闭后未取消后台任务");
                if (!wasCanceled || !lifetime1.IsCancellationRequested)
                    throw new Exception("确认关闭后应取消该页任务并释放会话");
                if (!ReferenceEquals(window.FindName("Browser"), browser2))
                    throw new Exception("关闭当前页后应切到相邻标签");

                // 窗口退出：取消保留，确认后关闭全部页并释放全部会话。
                var lifetime2 = TabLifetime(tab2);
                var restartTask = (Task)execute.Invoke(browser2, [slow, true])!;
                await WaitAsync(() => browser2.IsBusy, "第二个后台操作未开始");
                var cancelExit = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(item => item.Title == "未完成的操作")
                        ?? throw new Exception("关闭忙碌窗口应提示未完成操作");
                    if (ButtonByContent(dialog, "取消") is null) throw new Exception("确认框缺少取消"); dialog.DialogResult = false;
                }, DispatcherPriority.ApplicationIdle);
                window.Close();
                await cancelExit;
                await Task.Delay(80);
                if (!window.IsVisible || !browser2.IsBusy) throw new Exception("取消退出应保留窗口与后台任务");
                var confirmExit = window.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Application.Current.Windows.OfType<Window>().FirstOrDefault(item => item.Title == "未完成的操作")
                        ?? throw new Exception("关闭忙碌窗口应提示未完成操作");
                    (ButtonByContent(dialog, "确定") ?? throw new Exception("确认框缺少确定")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }, DispatcherPriority.ApplicationIdle);
                window.Close();
                await confirmExit;
                await WaitAsync(() => !window.IsVisible && !browser2.IsBusy, "确认退出后窗口未关闭");
                await WaitAsync(() => restartTask.IsCompleted, "退出后后台任务未取消");
                if (!lifetime2.IsCancellationRequested) throw new Exception("窗口退出未释放全部标签会话");
                Console.WriteLine("通过：后台传输切页继续、进度归原页、取消/确认关闭标签与窗口退出释放全部会话");
            }
            finally
            {
                if (window.IsVisible) window.Close();
            }
        }
        finally
        {
            foreach (var service in services) await service.DisposeAsync();
        }
    }
}
