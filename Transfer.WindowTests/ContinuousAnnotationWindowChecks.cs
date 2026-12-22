extern alias RemoteClient;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Transfer.Core.Remote;
using ClientBrowser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using ImageViewer = RemoteClient::RemoteFiles.Desktop.ImageViewer;

internal static partial class RemoteWindowChecks
{
    private static async Task CheckContinuousAnnotationAsync(string temp)
    {
        static void CheckSharedHeader(ImageViewer viewer, string imageName)
        {
            var title = (TextBlock)typeof(ImageViewer).GetField("titleText", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(viewer)!;
            var caption = (TextBlock)typeof(ImageViewer).GetField("annotationPathLabel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(viewer)!;
            if (title.Text != imageName || title.TextWrapping != TextWrapping.NoWrap
                || !Equals(title.ToolTip, viewer.CurrentPath) || !caption.Text.EndsWith(viewer.CurrentPath[..viewer.CurrentPath.LastIndexOf('/')]))
                throw new Exception("连续标注标题应与普通模式相同，换批后同步目录和文件名");
            var panel = FindDescendant<RemoteClient::RemoteFiles.Desktop.AnnotationPanel>(viewer)!;
            if (FindTextBlock(panel, panel.Model.BatchSummary.Replace(" · 批次 ", " · ", StringComparison.Ordinal)) is not { IsVisible: true }
                || FindTextBlock(panel, imageName) is not { IsVisible: true, Height: 32 })
                throw new Exception("两种模式应共用完整信息卡，文件名固定两行");
            var skip = FindButton(viewer, "跳过本批")!;
            if (skip.TranslatePoint(new Point(), viewer).Y >= 36
                || !System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(skip))
                throw new Exception("连续操作应嵌入原标题栏，仍可响应点击");
            var batch = FindTextBlock(viewer, viewer.CurrentPath.Split('/')[^2])!;
            var badge = (FrameworkElement)VisualTreeHelper.GetParent(batch);
            double Center(FrameworkElement item) => item.TranslatePoint(new Point(0, item.ActualHeight / 2), viewer).Y;
            // 文字/按钮共用中心；描边徽标刻意光学校正下移约 1 DIP，允许系统缩放后的像素舍入。
            if (Math.Abs(Center(title) - Center(caption)) > 1 || Math.Abs(Center(skip) - Center(badge)) > 1
                || Center(badge) - Center(title) < 0 || Center(badge) - Center(title) > 2)
                throw new Exception($"标题垂直中心不一致：目录 {Center(caption):F2}，文件名 {Center(title):F2}，批次 {Center(badge):F2}，跳过 {Center(skip):F2}");
            var end = FindButton(viewer, "结束连续标注")!;
            var group = VisualTreeHelper.GetParent((DependencyObject)skip.Parent) as Border;
            if (!ReferenceEquals(skip.Parent, end.Parent) || !ReferenceEquals(skip.Parent, batch.Parent)
                || group?.BorderBrush != viewer.FindResource("AnnotationActionBrush")
                || skip.Foreground != viewer.FindResource("AnnotationActionBrush") || end.Foreground != viewer.FindResource("AnnotationActionBrush"))
                throw new Exception("批次号和操作按钮应共用琥珀色细边框和配色");
            if (batch.TranslatePoint(new Point(), viewer).Y >= 36
                || batch.TranslatePoint(new Point(batch.ActualWidth, 0), viewer).X > skip.TranslatePoint(new Point(), viewer).X)
                throw new Exception("琥珀色批次提醒应位于顶部操作按钮左侧");
            if (title.TranslatePoint(new Point(title.ActualWidth, 0), viewer).X > batch.TranslatePoint(new Point(), viewer).X
                || caption.TranslatePoint(new Point(caption.ActualWidth, 0), viewer).X > title.TranslatePoint(new Point(), viewer).X)
                throw new Exception("目录、文件名和批次工具不应互相遮挡");
            var skipGlyph = (System.Windows.Shapes.Path)skip.Content;
            var endGlyph = (System.Windows.Shapes.Path)end.Content;
            if (skip.RenderSize != end.RenderSize
                || Math.Abs(skipGlyph.RenderedGeometry.Bounds.Height - endGlyph.RenderedGeometry.Bounds.Height) > .1
                || Math.Abs(skipGlyph.RenderedGeometry.Bounds.Width - endGlyph.RenderedGeometry.Bounds.Width) > .1)
                throw new Exception("跳过和结束按钮及图形显示尺寸应一致");
            var progress = FindTextBlocks(viewer).Single(text => System.Windows.Automation.AutomationProperties.GetName(text) == "底部标注进度");
            var runs = progress.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
            var icons = progress.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
                .Select(item => item.Child).OfType<System.Windows.Shapes.Path>().ToArray();

            if (progress.TranslatePoint(new Point(), viewer).Y < viewer.ActualHeight - 40
                || runs[0].Foreground != viewer.FindResource("SuccessBrush")
                || runs[2].Foreground != viewer.FindResource("AnnotationActionBrush")
                || icons.Length != 2 || icons[0].Stroke != viewer.FindResource("SuccessBrush")
                || icons[1].Stroke != viewer.FindResource("AnnotationActionBrush")
                || progress.Text.Contains("已标注") || progress.Text.Contains("剩余")
                || FindTextBlock(panel, "异常标注") is { IsVisible: true })
                throw new Exception("底部应使用绿色完成和琥珀色待办图标加数字，表单去掉重复标题");
        }
        string root = Path.Combine(temp, "continuous-annotation");
        string datePath = "A601/20261205/";
        string[] batches = ["3", "181_3", "182_3", "183_3"];
        var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 255 }, 4);
        void WriteImage(string folder)
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(root, folder, folder.EndsWith("182_3") ? "next.png" : "image.png")); encoder.Save(output);
        }
        foreach (string batch in batches) WriteImage(datePath + batch);
        WriteImage("A601/20261204/184_3");
        WriteImage("A601/20261203/184_3");
        string repositoryPath = Path.Combine(temp, "continuous-annotations.json");
        await File.WriteAllTextAsync(repositoryPath, JsonSerializer.Serialize(new
        {
            dictionary = new RemoteDictionary([new("category", "测试归类")], [new("plan", "测试方案")]),
            annotations = Array.Empty<RemoteAnnotation>()
        }));
        var repository = new JsonAnnotationRepository(repositoryPath);
        await repository.SaveAsync(new(datePath + "3", "A601", AutoLineDate: new(2026, 12, 5), BatchNumber: "3", ImageName: "image.png"));
        await using var service = new RemoteFileService(root, repository)
        {
            ListFilter = (_, _, entries) => Task.FromResult(new RemoteFilterResult(entries)),
            NgBatchQuery = (_, from, to, _) => Task.FromResult(batches.Select(batch => new RemoteBatchKey(new(2026, 12, 5), batch))
                .Append(new(new(2026, 12, 4), "184_3")).Append(new(new(2026, 12, 3), "184_3"))
                .Where(batch => batch.Date >= from && batch.Date <= to).ToArray())
        };
        service.Start(0);
        var endpoint = new RemoteFileClient("127.0.0.1", service.Port);
        var browser = new ClientBrowser();
        var host = new Window { Content = browser, Width = 1080, Height = 640 };
        Prepare(host); host.Show(); host.Activate();
        try
        {
            await browser.ConnectAsync(endpoint);
            ((DatePicker)NgPart(browser, "NgStartDate")).SelectedDate = new(2026, 12, 4);
            ((DatePicker)NgPart(browser, "NgEndDate")).SelectedDate = new(2026, 12, 5);
            typeof(ClientBrowser).GetMethod("SetLocalFilter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(browser, ["ng"]);
            await WaitAsync(() => !browser.IsBusy);
            await browser.OpenAsync((await endpoint.CallAsync(new("list"))).Entries!.Single());
            var overview = (FrameworkElement)browser.FindName("NgOverviewPanel");
            await FlushAsync(overview);
            var start = FindButton(overview, "连续标注 2026.12.05") ?? throw new Exception("日期旁缺少连续标注入口");
            if (start.Content is not StackPanel || FindTextBlock(start, "1/4") is null || start.ToolTip is null)
                throw new Exception("连续标注应集成到日期进度提示中，并有悬停说明");
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !browser.IsBusy && host.OwnedWindows.OfType<ImageViewer>().Any());
            var viewer = host.OwnedWindows.OfType<ImageViewer>().Single();
            await WaitAsync(() => FindImage(viewer)?.Source is not null && ((Button)AnnotationField(viewer, "categoryPicker")).IsEnabled);
            if (viewer.CurrentPath != datePath + "181_3/image.png" || FindTextBlock(viewer, "181_3") is null)
                throw new Exception("连续标注须跳过已完成批次并醒目展示完整前缀");
            await FlushAsync(viewer);
            CheckSharedHeader(viewer, "image.png");
            double originalWidth = viewer.Width;
            viewer.Width = 880;
            await FlushAsync(viewer);
            CheckSharedHeader(viewer, "image.png");
            viewer.Width = originalWidth;
            await FlushAsync(viewer);
            var baseline = new ImageViewer(endpoint, (await endpoint.CallAsync(new("list", datePath + "181_3"))).Entries!,
                viewer.CurrentPath, new RemoteClient::RemoteFiles.Desktop.AnnotationContext(datePath + "181_3", "baseline/" + datePath + "181_3", []))
                { Owner = host, Width = viewer.Width, Height = viewer.Height };
            Prepare(baseline); baseline.Show();
            try
            {
                await WaitAsync(() => FindImage(baseline)?.Source is not null);
                await FlushAsync(baseline); await FlushAsync(viewer);
                double Top(ImageViewer target) => ((Button)AnnotationField(target, "categoryPicker")).TranslatePoint(new Point(), target).Y;
                if (Math.Abs(Top(viewer) - Top(baseline)) > 1)
                    throw new Exception("相同窗口尺寸下，连续和普通标注的表单位置应完全一致");
            }
            finally { await CloseAsync(baseline); }

            var batchLabel = FindTextBlock(viewer, "181_3")!;
            if (batchLabel.Foreground != viewer.FindResource("AnnotationActionBrush"))
                throw new Exception("当前批次须使用醒目的主题琥珀色");
            foreach (string caption in new[] { "跳过本批", "结束连续标注" })
                if (FindButton(viewer, caption) is not { Content: System.Windows.Shapes.Path, ToolTip: not null })
                    throw new Exception("连续标注操作须使用有悬停说明的图标");
            SelectAnnotationOption(viewer, "categoryPicker", "测试归类");
            var note = (TextBox)AnnotationField(viewer, "noteBox"); note.Text = "第一批关键图";
            ((TextBox)AnnotationField(viewer, "operatorBox")).Text = "连续标注测试员";
            FindButtonByContent(viewer, "提交标注")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FlushAsync(viewer);
            if (!viewer.IsVisible || viewer.CurrentPath != datePath + "181_3/image.png" || note.Text != "第一批关键图")
                throw new Exception("表单校验失败须停留本批并保留草稿");
            // 下一批暂时无图片，检验已提交与下一批加载失败的边界。
            File.Delete(Path.Combine(root, datePath, "182_3", "next.png"));
            SelectAnnotationOption(viewer, "planPicker", "测试方案");
            FindButtonByContent(viewer, "提交标注")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => FindButton(viewer, "重试") is { IsVisible: true, IsEnabled: true });
            if (!viewer.IsVisible || (await endpoint.GetAnnotationHistoryAsync(datePath + "181_3")).Single().Note != "第一批关键图"
                || !FindTextBlocks(viewer).Any(text => text.Text.Contains("181_3 已保存")))
                throw new Exception("下一批失败不能关闭窗口或丢失上一批已保存提示");
            await File.WriteAllTextAsync(Path.Combine(root, datePath, "182_3", "next.png"), "invalid image");
            FindButton(viewer, "重试")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => viewer.CurrentPath == datePath + "182_3/next.png"
                && FindButton(viewer, "重试") is { IsVisible: true, IsEnabled: true });
            if (FindImage(viewer)?.Source is not null || FindButtonByContent(viewer, "提交标注") is { IsVisible: true, IsEnabled: true })
                throw new Exception("下一批主图读取失败须保留重试入口，不能显示可提交表单");
            WriteImage(datePath + "182_3");
            FindButton(viewer, "重试")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => viewer.CurrentPath == datePath + "182_3/next.png" && FindImage(viewer)?.Source is not null
                && FindButton(viewer, "跳过本批") is { IsEnabled: true });
            if (host.OwnedWindows.OfType<ImageViewer>().Single() != viewer
                || ((TextBox)AnnotationField(viewer, "noteBox")).Text.Length != 0
                || ((Button)AnnotationField(viewer, "categoryPicker")).Content?.ToString() == "测试归类"
                || ((TextBox)AnnotationField(viewer, "operatorBox")).Text != "连续标注测试员")
                throw new Exception("切批须复用窗口、重置草稿并保留操作人");
            CheckSharedHeader(viewer, "next.png");
            var oldClipboard = Clipboard.GetDataObject();
            try
            {
                Clipboard.Clear();
                var stage = (Grid)typeof(ImageViewer).GetField("stage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(viewer)!;
                stage.ContextMenu!.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await WaitAsync(() => Clipboard.ContainsFileDropList());
                if (Path.GetFileName(Clipboard.GetFileDropList()[0]) != "next.png" || !Clipboard.ContainsImage())
                    throw new Exception("切批后复制应保留当前图片与原文件双格式，不得复制首批旧图");
            }
            finally { if (oldClipboard is null) Clipboard.Clear(); else Clipboard.SetDataObject(oldClipboard); }
            ((TextBox)AnnotationField(viewer, "operatorBox")).Text = "跳过后操作人";
            var confirmSkip = viewer.Dispatcher.InvokeAsync(async () =>
            {
                await WaitAsync(() => viewer.OwnedWindows.Cast<Window>().Any(window => window.Title == "未提交的标注"));
                var confirmation = viewer.OwnedWindows.Cast<Window>().Single(window => window.Title == "未提交的标注");
                FindButtonByContent(confirmation, "确定")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }).Task.Unwrap();
            FindButton(viewer, "跳过本批")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await confirmSkip;
            await WaitAsync(() => viewer.CurrentPath == datePath + "183_3/image.png" && FindImage(viewer)?.Source is not null
                && FindButton(viewer, "跳过本批") is { IsEnabled: true });
            if (((TextBox)AnnotationField(viewer, "operatorBox")).Text != "跳过后操作人")
                throw new Exception("跳过批次也应在会话内保留操作人");
            SelectAnnotationOption(viewer, "categoryPicker", "测试归类");
            SelectAnnotationOption(viewer, "planPicker", "测试方案");
            FindButtonByContent(viewer, "提交标注")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !viewer.IsVisible);
            if (!((TextBlock)browser.FindName("StatusText")).Text.Contains("跳过 1 批，仍有 1 批未标注")
                || (await endpoint.GetAnnotationHistoryAsync(datePath + "182_3")).Length != 0
                || (await endpoint.GetAnnotationHistoryAsync("A601/20261204/184_3")).Length != 0)
                throw new Exception("跳过不能保存标注，不得越过所选日期");
            await FlushAsync(overview);
            FindButton(overview, "连续标注 2026.12.05")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !browser.IsBusy && host.OwnedWindows.OfType<ImageViewer>().Any());
            var resumed = host.OwnedWindows.OfType<ImageViewer>().Single();
            await WaitAsync(() => FindImage(resumed)?.Source is not null);
            if (resumed.CurrentPath != datePath + "182_3/next.png") throw new Exception("重新开始应仅进入仍未标注批次");
            browser.Disconnect();
            await WaitAsync(() => FindTextBlocks(resumed).Any(text => text.Text.Contains("连接已断开")));
            if (FindButton(resumed, "跳过本批") is { IsVisible: true, IsEnabled: true })
                throw new Exception("断开连接后不得继续操作旧标注会话");
            resumed.Close();
            await browser.ConnectAsync(endpoint);
            await browser.OpenAsync((await endpoint.CallAsync(new("list"))).Entries!.Single());
            await FlushAsync(overview);
            FindButton(overview, "连续标注 2026.12.05")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !browser.IsBusy && host.OwnedWindows.OfType<ImageViewer>().Any());
            var last = host.OwnedWindows.OfType<ImageViewer>().Single();
            await WaitAsync(() => FindImage(last)?.Source is not null && ((Button)AnnotationField(last, "categoryPicker")).IsEnabled);
            SelectAnnotationOption(last, "categoryPicker", "测试归类");
            SelectAnnotationOption(last, "planPicker", "测试方案");
            FindButtonByContent(last, "提交标注")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !last.IsVisible);
            if (!((TextBlock)browser.FindName("StatusText")).Text.Contains("当日 NG 批次已全部标注完成"))
                throw new Exception("最后一批成功应自动关窗并在主页提示完成");
            var pageStart = FindButton(overview, "连续标注当前页面") ?? throw new Exception("工具栏缺少连续标注入口");
            ((DatePicker)NgPart(browser, "NgStartDate")).SelectedDate = new(2026, 12, 3);
            if (pageStart.IsEnabled) throw new Exception("改动日期后不能用旧结果启动连续标注");
            FindButton(overview, "查询")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !browser.IsBusy && pageStart.IsEnabled);
            if (overview.FindName("NgDoneFilter") != null || overview.FindName("NgPendingFilter") != null
                || pageStart.ToolTip is not string hint || !hint.Contains("全部 2 批未标注"))
                throw new Exception("混合状态下应直接启动跨日期的两个待标注批次");
            pageStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !browser.IsBusy && host.OwnedWindows.OfType<ImageViewer>().Any());
            var acrossDays = host.OwnedWindows.OfType<ImageViewer>().Single();
            foreach (string date in new[] { "20261204", "20261203" })
            {
                await WaitAsync(() => acrossDays.CurrentPath == $"A601/{date}/184_3/image.png"
                    && FindImage(acrossDays)?.Source is not null && ((Button)AnnotationField(acrossDays, "categoryPicker")).IsEnabled);
                if (host.OwnedWindows.OfType<ImageViewer>().Single() != acrossDays)
                    throw new Exception("跨日期时须继续使用原标注窗口");
                SelectAnnotationOption(acrossDays, "categoryPicker", "测试归类");
                SelectAnnotationOption(acrossDays, "planPicker", "测试方案");
                FindButtonByContent(acrossDays, "提交标注")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await WaitAsync(() => !acrossDays.IsVisible && !pageStart.IsEnabled);
            if (!((TextBlock)browser.FindName("StatusText")).Text.Contains("当前页面 NG 批次已全部标注完成"))
                throw new Exception("工具栏连续标注结束时应提示当前页面完成");
            Console.WriteLine("通过：连续标注单日和总览入口、同窗跨日期、完整批次、重试和跳过、混合状态、断线停止及完成关窗");
        }
        finally { await CloseAsync(host); }
    }
}
