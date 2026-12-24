extern alias RemoteClient;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Transfer.Core.Remote;
using Browser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using NgDayRow = RemoteClient::RemoteFiles.Desktop.NgDayRow;
using Preview = RemoteClient::RemoteFiles.Desktop.NgBatchPreview;
using ClientTheme = RemoteClient::Transfer.Desktop.ThemeManager;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;

internal static class NgPreviewChecks
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in Visuals<T>(child)) yield return nested;
        }
    }

    private static byte[] Sample(int seed)
    {
        byte[] pixels = new byte[96 * 96];
        for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
                pixels[y * 96 + x] = (byte)(x % 16 == 0 || y % 16 == 0 ? 70 :
                    Math.Abs(x - y - seed * 2) < 2 ? 234 : 90 + (x + y + seed * 7) % 100);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(96, 96, 96, 96, PixelFormats.Gray8, null, pixels, 96)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static async Task CheckSessionAsync()
    {
        const string path = "A601/20261215/181_3/NG_003.png";
        var late = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var first = new Preview("A601/20261215/181_3", 1, (_, _) => late.Task);
        var old = first.ShowFullAsync(path);
        first.Dispose();
        using var next = new Preview(first.Path, 2, (_, _) => Task.FromResult(Sample(6)));
        var fresh = await next.ShowFullAsync(path);
        late.SetResult(Sample(3));
        if (await old != null || fresh == null || next.Reads != 1)
            throw new Exception("释放后的预览仍接收迟到图片或未读取新会话图片");

        var blocked = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var latest = new Preview(path, 3, (_, _) => blocked.Task);
        var cancelled = latest.ShowFullAsync(path);
        using var replacement = new Preview(path, 4, (_, _) => Task.FromResult(Sample(4)));
        latest.Dispose();
        blocked.SetResult(Sample(5));
        var only = await replacement.ShowFullAsync(path);
        if (await cancelled != null || only == null)
            throw new Exception("替换预览未取消旧请求");

        var listing = new TaskCompletionSource<RemoteEntry[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var disposed = new Preview(path, 5, (_, _) => Task.FromResult(Sample(1)));
        var loading = disposed.LoadAsync((_, _) => listing.Task);
        disposed.Dispose();
        listing.SetResult([new RemoteEntry("NG_001.png", path, false, 1, default, default)]);
        try { await loading; throw new Exception("释放后仍接收目录结果"); }
        catch (OperationCanceledException) when (disposed.Images.Length == 0) { }

        using var preferred = new Preview(path, 6, (_, _) => Task.FromResult(Sample(1)),
            _ => Task.FromResult<RemoteAnnotation?>(new RemoteAnnotation("A601/20261215/181_3",
                CategoryName: "外观异常", Note: "表面有轻微划伤", ImageName: "b.png")));
        preferred.SetImages([
            new RemoteEntry("a.png", path, false, 1, default, default),
            new RemoteEntry("b.png", path, false, 1, default, default)
        ]);
        await preferred.EnsurePreferredAsync();
        if (preferred.PreferredEntry?.Name != "b.png" || preferred.PreferredAnnotation?.CategoryName != "外观异常"
            || preferred.PreferredAnnotation?.Note != "表面有轻微划伤")
            throw new Exception("已标注批次未优先使用标注图片及标注信息");
    }

    internal static async Task RunAsync(string temp)
    {
        await CheckSessionAsync();
        string root = Path.Combine(temp, "ng-preview");
        DateTime date = DateTime.Today.AddDays(-1);
        var batches = Enumerable.Range(0, 16).Select(i => new RemoteBatchKey(date, $"{181 + i / 8}_{1 + i % 8}"))
            .Append(new RemoteBatchKey(date.AddDays(-1), "182_3")).ToArray();
        foreach (var batch in batches)
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "A601", batch.Date.ToString("yyyyMMdd"), batch.Batch));
            int count = batch.Date != date ? 1 : batch.Batch switch { "182_3" => 18, "181_1" => 3, _ => 0 };
            for (int i = 0; i < count; i++) File.WriteAllBytes(Path.Combine(dir.FullName, $"NG_{i+1:000}.png"), Sample(i));
        }
        foreach (string name in new[] { "A602", "A603", "A604" })
            Directory.CreateDirectory(Path.Combine(root, name));
        var repository = new JsonAnnotationRepository(Path.Combine(temp, "ng-preview.json"));
        async Task AnnotateAsync(DateTime day, string batch, string image, string category, string note)
        {
            await repository.SaveAsync(new RemoteAnnotation(
                FolderPath: $"A601/{day:yyyyMMdd}/{batch}", EquipmentNo: "A601", EquipmentType: "616",
                AutoLineDate: day, BatchNumber: batch, CategoryName: category, PlanName: "方案", Note: note,
                Operator: "tester", UpdatedAt: DateTime.UtcNow, ImageName: image));
        }
        await AnnotateAsync(date, "182_3", "NG_003.png", "外观异常", "表面有轻微划伤，建议人工复检");
        await AnnotateAsync(date.AddDays(-1), "182_3", "NG_001.png", "异物", "边缘附着异物，需人工复检");
        await repository.SaveAsync(new RemoteAnnotation($"A602/{date:yyyyMMdd}/182_3", "A602", "616", date,
            "182_3", "外观异常", "方案", "", "tester", DateTime.UtcNow, "NG_003.png"));
        int queries = 0, exportQueries = 0, reportQueries = 0;
        bool legacy = true;
        async IAsyncEnumerable<NgImageExportRow> ReadBatches(NgImageExportFilter filter,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            Interlocked.Increment(ref exportQueries);
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            if (filter.StartDate > date || filter.EndDate < date) throw new Exception("机台状态日期范围错误");
            yield return new(date, "616", "A601", "181_3", "", "");
            yield return new(date, "616", "A601", "182_3", "", "");
            yield return new(date, "616", "A602", "182_3", "", "");
            yield return new(date, "616", "A603", "182_3", "", "");
        }
        var withStatistics = new RemoteWindowChecks.GatedAnnotationRepository(repository)
        {
            BeforeReportAsync = _ => { Interlocked.Increment(ref reportQueries); return Task.CompletedTask; },
            Statistics = day => legacy ? (day == date ? [new("616", 2, 2)] : []) : day == date
                ? [
                    new("616", 158, 4) { Machines = [new("A601", 150, 3), new("A602", 8, 0), new("A603", 0, 1)] },
                    new("9100", 518, 25) { Machines = [new("A605", 518, 25)] },
                    new("AR3000", 118, 132) { Machines = [new("A606", 118, 132)] },
                    new("AR7000", 56, 0) { Machines = [new("A607", 56, 0)] }
                ]
                : []
        };
        withStatistics.Release.TrySetResult();
        await using var service = new RemoteFileService(root, withStatistics)
        {
            ListFilter = (_, _, entries) => Task.FromResult(new RemoteFilterResult(entries)),
            NgImageExportQuery = ReadBatches,
            NgBatchQuery = (_, _, _, _) => { Interlocked.Increment(ref queries); return Task.FromResult(batches); }
        };
        service.Start(0);
        var window = new ClientWindow(Path.Combine(temp, "ng-view.json"))
        {
            Width = 1280, Height = 837, Left = -12000, Top = 0, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var browser = default(Browser);
        var view = default(RemoteClient::RemoteFiles.Desktop.NgOverviewView);
        T Part<T>(string name) where T : class => (T)view!.FindName(name);
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Capture(string filename)
        {
                if (Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW") is { Length: > 0 } folder)
                {
                    window.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(2080, 1360, 156, 156, PixelFormats.Pbgra32);
                    bitmap.Render((FrameworkElement)window.Content);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(folder, filename));
                    encoder.Save(output);
                }
        }
        void Toggle(string name) { Click(Part<Button>(name)); window.UpdateLayout(); }
        string BatchPath(DateTime day, string name) =>
            view!.Model.Rows.First(row => row.Date.Date == day.Date).VisibleBatches.First(batch => batch.Name == name).Path;
        Button Row(string path) => Visuals<Button>(view!).First(b => b.DataContext is RemoteNgBatch batch && batch.Path == path);
        Preview Current() => (Preview)(typeof(RemoteClient::RemoteFiles.Desktop.NgOverviewView).GetField("preview", Hidden)?.GetValue(view)
            ?? throw new Exception("未创建 NG 预览"));
        TextBlock Meta(string name) => Part<TextBlock>(name);
        async Task Wait(Func<bool> ready, string reason)
        {
            for (int i = 0; i < 300 && !ready(); i++) await Task.Delay(20);
            if (!ready())
                throw new Exception($"{reason}，窗格 {Part<Border>("Gallery").Visibility}，批次 {Meta("MetaBatch").Text}，图片 {Meta("MetaImage").Text}，分类 {Meta("MetaCategory").Text}，备注 {Meta("MetaNote").Text}，{Part<TextBlock>("GalleryMessage").Text}");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        bool initial = ClientTheme.IsDark;
        try
        {
            window.Show();
            ((TextBox)window.FindName("EndpointBox")).Text = $"127.0.0.1:{service.Port}";
            Click((Button)window.FindName("ConnectButton"));
            for (int i = 0; i < 300 && (window.FindName("Browser") is not Browser || ((Browser)window.FindName("Browser")).IsBusy); i++) await Task.Delay(20);
            browser = (Browser)(window.FindName("Browser") ?? throw new Exception("连接后应创建服务器标签"));
            for (int i = 0; i < 300 && ((DataGrid)browser.FindName("FileGrid")).Items.Count == 0; i++) await Task.Delay(20);
            view = browser.Overview;
            var files = (DataGrid)browser.FindName("FileGrid");
            await Wait(() => files.Items.Count == 4 && browser.IsEnabled, "连接测试端");
            var ng = (Button)browser.FindName("NgShortcut");
            var browse = (Button)browser.FindName("BrowseShortcut");
            if (Visuals<CheckBox>(browser).Any(check => check.Content as string == "只看NG"))
                throw new Exception("文件浏览不应再显示只看NG");
            Click(ng);
            await Wait(() => !browser.IsBusy && view.IsVisible && view.Model.Path == "A601", "开始标注自动进入首个机台");
            // 首次打开立即检查，未选中的机台也必须有状态，且不逐台读取批次。
            window.UpdateLayout();
            var tree = (TreeView)browser.FindName("FolderTree");
            void CheckMachineDots()
            {
                foreach (string name in new[] { "A601", "A602", "A603", "A604" })
                {
                    var machine = Visuals<TreeViewItem>(tree).First(item => item.Tag is RemoteEntry entry && entry.Name == name);
                    var dot = Visuals<System.Windows.Shapes.Ellipse>((FrameworkElement)machine.Header).Single();
                    // A604 在所选日期没有 NG 批次，同样没有待办。
                    string brush = name is "A602" or "A604" ? "SuccessBrush" : "AnnotationActionBrush";
                    if (!dot.IsVisible || dot.Fill != browser.FindResource(brush))
                        throw new Exception($"首次进入时机台 {name} 的标注状态错误");
                }
            }
            CheckMachineDots();
            if (queries != 1 || exportQueries != 1 || reportQueries != 1)
                throw new Exception("旧版机型统计应通过两次范围查询补齐全部机台，不逐台读取");
            legacy = false;
            Click(browse);
            await Wait(() => !browser.IsBusy && !view.IsVisible, "返回文件浏览");
            Click((Button)browser.FindName("UpButton"));
            await Wait(() => !browser.IsBusy && files.Items.Count == 4 && files.Items.OfType<RemoteEntry>().Any(item => item.Name == "A601"), "返回共享目录");
            queries = 0;
            Click(ng);
            await Wait(() => !browser.IsBusy && view.IsVisible && view.Model.Rows.Count == 2, "侧栏进入 NG 总览");
            window.UpdateLayout();
            CheckMachineDots();
            if (exportQueries != 1 || reportQueries != 1) throw new Exception("新版机台统计不应重复查询报表");
            if (view.Model.Path != "A601" || !Selector.GetIsSelected(ng) || Selector.GetIsSelected(browse) ||
                ng.Tag as string != "开始标注" || browser.PageTitle != "开始标注")
                throw new Exception("开始标注入口与页面不同步");
            if (view.IsDetails) throw new Exception("首次进入应默认使用矩阵");
            var folderButton = Row(BatchPath(date, "181_1"));
            Click(folderButton);
            window.UpdateLayout();
            if (!Selector.GetIsSelected(folderButton) || !Part<Button>("OpenSelection").IsVisible ||
                ((Border)browser.FindName("CommandBar")).IsVisible)
                throw new Exception("文件夹单击应选中并显示标注操作，隐藏文件命令栏");
            Capture("ng-matrix.png");
            Toggle("StatisticsButton");
            if (Part<TextBlock>("TotalRate").Text != $"{100.0 * 850 / 1011:0.#}%" ||
                Part<ItemsControl>("NgEquipmentStatistics").Items.Count != 4)
                throw new Exception("全机型统计应显示四个机型及加权总完成率");
            Capture("ng-statistics.png");
            Toggle("StatisticsButton");
            var listingPane = (Border)browser.FindName("ListingPane");
            var footerSlot = (Decorator)browser.FindName("FooterSlot");
            Toggle("ViewMode");
            var gallery = Part<Border>("Gallery");
            var image = Part<Image>("PreviewImage");
            var previewHost = Part<Grid>("PreviewHost");
            var listPane = Part<Border>("ListPane");
            var paneFooterHost = Part<Decorator>("PaneFooterHost");
            var listColumn = (ColumnDefinition)view.FindName("ListColumn");
            if (gallery.Visibility == Visibility.Visible || image.Source is not null || Meta("MetaBatch").Text != "")
                throw new Exception("未选中批次时不应展示图片窗格");
            if (listingPane.BorderThickness != new Thickness(0) || paneFooterHost.Child is not Border || footerSlot.Child is not null)
                throw new Exception("明细模式的列表卡片或状态栏归位失败");

            string currentBatch = BatchPath(date, "182_3");
            string unannotated = BatchPath(date, "181_1");
            string previousBatch = BatchPath(date.AddDays(-1), "182_3");
            Click(Row(unannotated));
            await Wait(() => gallery.Visibility == Visibility.Collapsed && image.Source is null && Meta("MetaBatch").Text == "", "未标注批次不显示图片窗格");
            var previewButton = Part<Button>("GalleryToggle");
            if (!previewButton.IsVisible || previewButton.IsEnabled || Selector.GetIsSelected(previewButton))
                throw new Exception("未标注批次的图片预览入口应置灰");
            if (!Selector.GetIsSelected(Row(unannotated)))
                throw new Exception("未标注批次选中状态丢失");

            var previewTimer = System.Diagnostics.Stopwatch.StartNew();
            Click(Row(currentBatch));
            await Wait(() => gallery.Visibility == Visibility.Visible && image.Source is not null
                && Meta("MetaBatch").Text == "182_3" && Meta("MetaImage").Text == "NG_003.png"
                && Meta("MetaCategory").Text == "外观异常" && Meta("MetaNote").Text == "表面有轻微划伤，建议人工复检",
                "标注批次应显示标注图片、异常分类与备注");
            previewTimer.Stop();
            var active = Current();
            if (active.Session != view.SessionVersion || active.Reads != 1 || active.BytesRead <= 0)
                throw new Exception("NG 大图预览会话或读取次数异常");
            if (listColumn.Width.Value != 324 || Math.Abs(listPane.ActualWidth - 320) > 1
                || gallery.ActualWidth <= view.ActualWidth * 0.58)
                throw new Exception($"左侧批次卡片未收窄或右侧图片卡片过窄：{listColumn.Width.Value}, {listPane.ActualWidth}, {gallery.ActualWidth}/{view.ActualWidth}");
            if (image.Stretch != Stretch.Uniform || Math.Abs(image.ActualWidth - image.ActualHeight) > 2
                || Math.Abs(image.ActualWidth - Math.Min(previewHost.ActualWidth, previewHost.ActualHeight)) > 2
                || image.Clip is not RectangleGeometry { RadiusX: 4, RadiusY: 4 })
                throw new Exception($"标注图片未等比适配预览区或缺少圆角：{image.ActualWidth}x{image.ActualHeight}，预览区 {previewHost.ActualWidth}x{previewHost.ActualHeight}");
            if (Meta("MetaCategoryLabel").Visibility != Visibility.Visible || Meta("MetaNoteLabel").Visibility != Visibility.Visible)
                throw new Exception("异常分类或备注标签未显示");
            Capture("ng-preview.png");
            var scroll = Part<ScrollViewer>("NgOverviewScroll");
            window.Height = 600;
            window.UpdateLayout();
            scroll.ScrollToEnd();
            window.UpdateLayout();
            await Task.Delay(300);
            if (scroll.VerticalOffset <= 0 || Current() != active || active.Reads != 1)
                throw new Exception("停止滚动后不应重读标注图片");
            Console.WriteLine($"预览开启 {previewTimer.ElapsedMilliseconds} ms，{active.Reads} 次，{active.BytesRead} 字节。滚动结束 300 ms 后无新增读取。");
            scroll.ScrollToHome();
            window.UpdateLayout();

            var currentDay = Visuals<Expander>(view).First(expander => expander.DataContext is NgDayRow row && row.Date.Date == date.Date);
            currentDay.IsExpanded = false;
            await Wait(() => gallery.Visibility == Visibility.Collapsed && image.Source is null
                && Meta("MetaBatch").Text == "" && active.Token.IsCancellationRequested, "收起日期应释放图片");
            if (Selector.GetIsSelected(Row(currentBatch)))
                throw new Exception("收起日期未清除批次选中");
            currentDay.IsExpanded = true;
            window.UpdateLayout();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (gallery.Visibility == Visibility.Visible || Meta("MetaBatch").Text != "")
                throw new Exception("重新展开日期后仍需再次选中批次");

            Click(Row(currentBatch));
            await Wait(() => gallery.Visibility == Visibility.Visible && image.Source is not null
                && Meta("MetaImage").Text == "NG_003.png", "重新选中应显示图片");
            if (!previewButton.IsEnabled || !Selector.GetIsSelected(previewButton) || System.Windows.Automation.AutomationProperties.GetName(previewButton) != "收起预览")
                throw new Exception("已打开图片时工具栏应提供收起预览操作");
            var reopened = Current();
            if (ReferenceEquals(reopened, active))
                throw new Exception("收起后未重建 NG 预览");
            Toggle("GalleryToggle");
            await Wait(() => gallery.Visibility == Visibility.Collapsed && image.Source is null
                && reopened.Token.IsCancellationRequested, "收起图片窗格应释放图片");
            if (!previewButton.IsEnabled || Selector.GetIsSelected(previewButton) || System.Windows.Automation.AutomationProperties.GetName(previewButton) != "图片预览")
                throw new Exception("收起图片后应能重新打开预览");
            scroll.ScrollToEnd();
            window.UpdateLayout();
            await Task.Delay(300);
            if (scroll.VerticalOffset <= 0 || typeof(RemoteClient::RemoteFiles.Desktop.NgOverviewView).GetField("preview", Hidden)!.GetValue(view) is not null
                || image.Source is not null || reopened.Reads != 1 || reopened.Images.Length != 0)
                throw new Exception("关闭预览后不能残留图片、重建会话或继续读取");
            Console.WriteLine("预览关闭后滚动 300 ms，无新增读取，图片与目录缓存已释放。");
            scroll.ScrollToHome();
            window.Height = 837;
            window.UpdateLayout();
            Toggle("GalleryToggle");
            await Wait(() => gallery.Visibility == Visibility.Visible && image.Source is not null
                && Meta("MetaImage").Text == "NG_003.png", "展开图片窗格应恢复图片");

            var previousDay = Visuals<Expander>(view).First(expander => expander.DataContext is NgDayRow row && row.Date.Date == date.AddDays(-1));
            previousDay.IsExpanded = true;
            window.UpdateLayout();
            var beforeSwitch = Current();
            Click(Row(previousBatch));
            await Wait(() => Meta("MetaImage").Text == "NG_001.png" && Meta("MetaCategory").Text == "异物"
                && Meta("MetaNote").Text == "边缘附着异物，需人工复检" && image.Source is not null
                && beforeSwitch.Token.IsCancellationRequested, "前一天同名批次应切换图片来源与标注信息");

            var rows = view.Model.Rows;
            Toggle("MatrixMode");
            if (!previewButton.IsEnabled || !previewButton.IsVisible) throw new Exception("已选中标注文件夹应提供预览入口");
            if (gallery.Visibility == Visibility.Visible || image.Source is not null
                || listingPane.BorderThickness != new Thickness(1) || footerSlot.Child is not Border
                || paneFooterHost.Child is not null)
                throw new Exception("切回卡片视图未释放图片窗格或恢复文件列表外壳");
            Toggle("GalleryToggle");
            await Wait(() => gallery.Visibility == Visibility.Visible && image.Source is not null
                && Meta("MetaImage").Text == "NG_001.png" && Meta("MetaCategory").Text == "异物", "切回明细视图应恢复预览");
            if (listingPane.BorderThickness != new Thickness(0) || paneFooterHost.Child is not Border || footerSlot.Child is not null)
                throw new Exception("切回明细视图未恢复卡片外壳或状态栏");
            if (queries != 1 || !ReferenceEquals(rows, view.Model.Rows))
                throw new Exception("视图切换不应重复查询");

            window.Width = window.MinWidth;
            Toggle("RangeButton");
            if (!Part<DatePicker>("NgStartDate").IsVisible || !Part<DatePicker>("NgEndDate").IsVisible)
                throw new Exception("窄窗应能展开日期编辑");
            Capture("ng-narrow.png");
            Toggle("RangeButton");
            var beforeBrowse = Current();
            Click(browse);
            if (Selector.GetIsSelected(ng) || Selector.GetIsSelected(browse) || !files.IsVisible)
                throw new Exception("机台目录切回列表后应只突出当前树节点");
            if (image.Source is not null || beforeBrowse.Token.IsCancellationRequested is false || footerSlot.Child is not Border)
                throw new Exception("侧栏切回文件浏览未释放预览或状态栏");
            Click(ng);
            await Wait(() => view.IsVisible && !browser.IsBusy && !view.IsDetails, "重新进入 NG 应恢复矩阵");
            Toggle("ViewMode");
            await Wait(() => view.IsVisible && !browser.IsBusy && image.Source is not null
                && Meta("MetaImage").Text == "NG_001.png" && paneFooterHost.Child is Border && footerSlot.Child is null, "重新进入 NG");
            var beforeDisconnect = Current();
            browser.Disconnect();
            if (image.Source is not null || !beforeDisconnect.Token.IsCancellationRequested)
                throw new Exception("断线仍残留预览");
        }
        finally { window.Close(); ClientTheme.Apply(initial, false, false); }
        Console.WriteLine("通过：NG 双卡片预览、底部标注信息、未标注隐藏、收日期释放、布局与圆角、视图/标签切换及断线清理");
    }
}
