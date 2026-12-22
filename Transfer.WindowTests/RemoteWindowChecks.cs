extern alias RemoteServer;
extern alias RemoteClient;
using System.IO;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Transfer.Core.Remote;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;
using ServerWindow = RemoteServer::RemoteFiles.Server.MainWindow;
using ClientBrowser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using TextViewer = RemoteClient::RemoteFiles.Desktop.TextViewer;
using ImageViewer = RemoteClient::RemoteFiles.Desktop.ImageViewer;
using AnnotationContext = RemoteClient::RemoteFiles.Desktop.AnnotationContext;
using AnnotationPanel = RemoteClient::RemoteFiles.Desktop.AnnotationPanel;
using ImageThumbItem = RemoteClient::RemoteFiles.Desktop.ImageThumbItem;
using ProcessViewer = RemoteClient::RemoteFiles.Desktop.ProcessViewer;

internal static partial class RemoteWindowChecks
{
    private static void SaveSidebarPreview(FrameworkElement surface, string name)
    {
        if (Environment.GetEnvironmentVariable("FILETRANSFER_SHELL_PREVIEW") is not { Length: > 0 } folder) return;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth * 2),
            (int)Math.Ceiling(surface.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(output);
    }

    public static async Task RunGroupAsync(string group, string temp)
    {
        switch (group)
        {
            case "state": await AnnotationStateChecks.RunAsync(); await BrowserStateChecks.RunNavigationAsync(); await NgProgressStateChecks.RunAsync(); break;
            case "batch-identity": await CheckBatchIdentityAsync(temp); break;
            case "file-operations": await FileOperationChecks.RunAsync(temp); break;
            case "client-services": await ClientServiceChecks.RunAsync(temp); break;
            case "ng-export": await NgImageExportChecks.RunAsync(temp); await NgImageExportWindowChecks.RunAsync(); break;
            case "report-state": await ReportViewModelChecks.RunAsync(); break;
            case "viewer-state": await ViewerStateChecks.RunAsync(); break;
            case "ng-overview": await NgOverviewViewChecks.RunAsync(); break;
            case "ng-preview": await NgPreviewChecks.RunAsync(temp); break;
            case "continuous-annotation": await DayAnnotationChecks.RunStateAsync(); await CheckContinuousAnnotationAsync(temp); break;
            case "navigation": await CheckNavigationBusyAsync(temp); break;
            case "images": await CheckImageViewerGroupAsync(temp); break;
            case "logs": await CheckLogDirectoryOpeningAsync(temp); break;
            case "annotation": await CheckAnnotationReopenAsync(temp); await CheckServerAnnotationPanelAsync(temp); await CheckAnnotationWriteNavigationAsync(temp); break;
            case "interaction": await CheckNextNgBatchAsync(temp); break;
            case "annotation-report": await CheckAnnotationReportWindowAsync(temp); break;
            default: throw new ArgumentException("未知测试分组：" + group);
        }
    }
    public static async Task RunAsync(string temp)
    {
        if (typeof(ClientWindow).Assembly.GetType("RemoteFiles.Client.EndpointSettingsService") is null
            || typeof(ClientWindow).Assembly.GetType("RemoteFiles.Client.ClientUpdateService") is null)
            throw new Exception("连接配置和更新应由独立服务负责");
        if (typeof(ClientBrowser).Assembly.GetType("RemoteFiles.Desktop.ClipboardTransferService") is null)
            throw new Exception("远程复制的文件准备应由独立服务负责");
        if (typeof(ClientBrowser).Assembly.GetType("RemoteFiles.Desktop.RemoteFileOperationService") is null)
            throw new Exception("上传与归档操作应由独立服务负责");
        await AnnotationStateChecks.RunAsync();
        await BrowserStateChecks.RunNavigationAsync();
        await NgProgressStateChecks.RunAsync();
        await FileOperationChecks.RunAsync(temp);
        await ClientServiceChecks.RunAsync(temp);
        await NgImageExportChecks.RunAsync(temp);
        await NgImageExportWindowChecks.RunAsync();
        await ReportViewModelChecks.RunAsync();
        await ViewerStateChecks.RunAsync();
        await NgOverviewViewChecks.RunAsync();
        await DayAnnotationChecks.RunStateAsync();
        await CheckBatchIdentityAsync(temp);
        CheckLegacyClientSettingsMigration(temp);
        await CheckNavigationBusyAsync(temp);
        await CheckLogDirectoryOpeningAsync(temp);
        await CheckAnnotationReopenAsync(temp);
        await CheckServerAnnotationPanelAsync(temp);
        await CheckAnnotationWriteNavigationAsync(temp);
        await CheckAnnotationReportWindowAsync(temp);
        await CheckNextNgBatchAsync(temp);
        await CheckContinuousAnnotationAsync(temp);
        string root = Path.Combine(temp, "remote-ui"); Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "文本"));
        await File.WriteAllTextAsync(Path.Combine(root, "文本", "编辑.json"), "{\"值\":1}");
        await File.WriteAllTextAsync(Path.Combine(root, "ignored.dat"), "其他类型");
        foreach (string name in new[] { "late.png", "early.png" })
        {
            var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255 }, 8);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(root, name)); encoder.Save(output);
        }
        File.SetCreationTimeUtc(Path.Combine(root, "early.png"), DateTime.UtcNow.AddDays(-1));
        string serverConfig = Path.Combine(temp, "remote-server-ui.json");
        var server = new ServerWindow(serverConfig);
        Prepare(server); server.Show();
        ((TextBox)server.FindName("RootBox")).Text = root;
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start(); int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        ((TextBox)server.FindName("PortBox")).Text = port.ToString();
        Click(server, "StartButton");
        var serverBrowser = (UserControl)server.FindName("Browser");
        await WaitAsync(() => ((DataGrid)serverBrowser.FindName("FileGrid")).Items.Count == 4);
        Console.WriteLine("通过：新服务端启动并在本地浏览共享根目录");
        string blocked = Path.Combine(temp, "settings-blocked");
        await File.WriteAllTextAsync(blocked, "file, not directory");
        var blockedClient = new ClientWindow(Path.Combine(blocked, "client.json")); Prepare(blockedClient); blockedClient.Show();
        ((TextBox)blockedClient.FindName("EndpointBox")).Text = $"127.0.0.1:{port}"; Click(blockedClient, "ConnectButton");
        await WaitAsync(() => ((Button)blockedClient.FindName("ConnectButton")).IsEnabled
            && ((TextBlock)blockedClient.FindName("StatusText")).Text.StartsWith("已连接"));
        if (!((TextBlock)blockedClient.FindName("StatusText")).Text.StartsWith("已连接")) throw new Exception("配置无法保存时不应断开成功的连接");
        await CloseAsync(blockedClient);
        string connectionSettings = Path.Combine(temp, "remote-client-ui.json");
        await File.WriteAllTextAsync(connectionSettings, JsonSerializer.Serialize(new { Host = "localhost", Port = port }));
        var client = new ClientWindow(connectionSettings); Prepare(client); client.Show();
        var endpointBox = (TextBox)client.FindName("EndpointBox");
        if (endpointBox.Text != $"localhost:{port}")
            throw new Exception("地址输入框应读取旧版连接设置");
        ((Button)client.FindName("AddServerTabButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var presetList = (ListBox)client.FindName("ServerChooserList");
        foreach (int suffix in new[] { 181, 182, 183 })
            if (!presetList.Items.OfType<ListBoxItem>().Any(item => Equals(item.Tag, $"10.100.40.{suffix}:9501"))
                || presetList.Items.OfType<ListBoxItem>().Any(item => Equals(item.Tag, $"10.100.40.{suffix}:9502")))
                throw new Exception("三台服务器只能预置 9501 端口");
        presetList.SelectedItem = presetList.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, "10.100.40.183:9501"));
        if (endpointBox.Text != "10.100.40.183:9501") throw new Exception("选择预设应填入完整地址");
        ((System.Windows.Controls.Primitives.Popup)client.FindName("ServerChooserPopup")).IsOpen = false;
        endpointBox.Text = $"127.0.0.1:{port}";
        if (endpointBox.Text != $"127.0.0.1:{port}") throw new Exception("手动输入应更新待连接的地址和端口");
        Click(client, "ConnectButton");
        var browser = (ClientBrowser)client.FindName("Browser"); var grid = (DataGrid)browser.FindName("FileGrid");
        var tree = (TreeView)browser.FindName("FolderTree");
        // 目录先于异步保存完成，等保存结束的连接状态出现后再重开。
        await WaitAsync(() => grid.Items.Count == 4 && ((Button)client.FindName("ConnectButton")).IsEnabled
            && ((TextBlock)client.FindName("StatusText")).Text.StartsWith("已连接"));
        var reopenedSettings = new ClientWindow(connectionSettings); Prepare(reopenedSettings); reopenedSettings.Show();
        var reopenedEndpoints = (TextBox)reopenedSettings.FindName("EndpointBox");
        if (reopenedEndpoints.Text != $"127.0.0.1:{port}")
            throw new Exception("应保存并恢复最近连接的自定义地址和端口");
        await CloseAsync(reopenedSettings);
        endpointBox.Text = "127.0.0.1:65536";
        Click(client, "ConnectButton");
        if (!((TextBlock)client.FindName("StatusText")).Text.Contains("65535") || grid.Items.Count != 4)
            throw new Exception("无效端口应提示范围并保留当前目录");
        endpointBox.Text = $"127.0.0.1:{port}";
        Console.WriteLine("通过：服务端地址输入、预设列表、旧配置与最近连接恢复");
        var rootOrder = grid.Items.Cast<RemoteEntry>().ToArray();
        if (rootOrder.SkipWhile(e => e.IsDirectory).Any(e => e.IsDirectory))
            throw new Exception("按名称排序未把文件夹排在文件前");
        if (grid.Columns[0].SortDirection != System.ComponentModel.ListSortDirection.Ascending)
            throw new Exception("初次连接未默认按名称升序排序");
        var copyPath = (Button?)browser.FindName("CopyPathButton") ?? throw new Exception("缺少复制完整路径入口");
        copyPath.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string expectedPath = $"127.0.0.1:{port}/{Path.GetFileName(root)}";
        if (Clipboard.GetText() != expectedPath) throw new Exception("复制的完整路径不正确");
        Clipboard.Clear();
        grid.UpdateLayout();
        var nameHeader = FindHeader(grid, "名称") ?? throw new Exception("没有名称表头");
        if (browser.FindName("ColumnSettingsButton") is not null)
            throw new Exception("显示列入口不应占用工具栏");
        var columnMenu = nameHeader.ContextMenu ?? throw new Exception("列设置应由表头右键打开");
        columnMenu.PlacementTarget = nameHeader;
        columnMenu.IsOpen = true;
        await FlushAsync(grid);
        var createdOption = columnMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "创建时间"));
        var createdColumn = grid.Columns.Single(column => column.SortMemberPath == "CreatedLocal");
        var modifiedColumn = grid.Columns.Single(column => column.SortMemberPath == "ModifiedLocal");
        createdOption.IsChecked = false;
        createdOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (createdColumn.Visibility != Visibility.Collapsed || modifiedColumn.Visibility != Visibility.Visible)
            throw new Exception("两个时间列应能分别隐藏");
        createdOption.IsChecked = true;
        createdOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        columnMenu.IsOpen = false;
        if (createdColumn.Visibility != Visibility.Visible) throw new Exception("隐藏后的时间列应能恢复显示");
        Console.WriteLine("通过：复制当前完整路径与单独控制时间列");
        var selectionText = (TextBlock)client.FindName("SelectionText");
        string rootCountText = $"{grid.Items.Count} 项";
        if (selectionText.Text != rootCountText || browser.FindName("ItemCountText") is not null)
            throw new Exception("文件总数应只显示在状态栏");
        grid.SelectedItems.Add(grid.Items[0]);
        grid.SelectedItems.Add(grid.Items[1]);
        await WaitAsync(() => selectionText.Text.Contains("已选择 2 项"));
        grid.SelectedItems.Clear();
        await WaitAsync(() => selectionText.Text == rootCountText);
        Console.WriteLine("通过：状态栏显示已选择数量");
        CheckNamePresentation(grid);
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        await FlushAsync(grid);
        CheckFileDragGesture(browser, grid);
        await CheckDragPreviewAsync(client, new RemoteFileClient("127.0.0.1", port), grid, temp);
        var treeRoot = (TreeViewItem)tree.Items[0];
        var textFolder = treeRoot.Items.Cast<TreeViewItem>().Single(n => ((RemoteEntry)n.Tag).Name == "文本");
        textFolder.IsExpanded = true;
        await WaitAsync(() => textFolder.Items.Count == 1 && textFolder.Items[0] is TreeViewItem);
        textFolder.IsSelected = true;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count == 1);
        Console.WriteLine("通过：客户端连接、左侧树展开与文件夹选择更新右侧列表");
        var dragData = new RemoteClient::RemoteFiles.Desktop.RemoteFileDataObject(
            new RemoteFileClient("127.0.0.1", port),
            new[] { new RemoteEntry("文本", "文本", true, 0, DateTime.UtcNow, DateTime.UtcNow) });
        if (!dragData.DescriptorNames().Contains("文本\\编辑.json")) throw new Exception("拖出数据未包含子文件描述");
        var contents = new System.Runtime.InteropServices.ComTypes.FORMATETC
        {
            cfFormat = (short)RemoteClient::RemoteFiles.Desktop.RemoteFileDataObject.ContentsFormatId,
            dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = dragData.DescriptorNames().ToList().IndexOf("文本\\编辑.json"),
            tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_ISTREAM
        };
        dragData.GetData(ref contents, out var medium);
        if (medium.tymed != System.Runtime.InteropServices.ComTypes.TYMED.TYMED_ISTREAM) throw new Exception("拖出内容不是流格式");
        var dragStream = (System.Runtime.InteropServices.ComTypes.IStream)System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(medium.unionmember);
        var dragBytes = new byte[256];
        IntPtr dragRead = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            dragStream.Read(dragBytes, dragBytes.Length, dragRead);
            int length = System.Runtime.InteropServices.Marshal.ReadInt32(dragRead);
            if (!System.Text.Encoding.UTF8.GetString(dragBytes, 0, length).Contains("值")) throw new Exception("拖出流内容不正确");
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(dragRead);
            System.Runtime.InteropServices.Marshal.Release(medium.unionmember);
        }
        Console.WriteLine("通过：拖出时按需读取远程文件内容");
        IntPtr dragComPtr = System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(
            dragData, typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
        if (dragComPtr == IntPtr.Zero) throw new Exception("拖出数据对象无法提供 COM 接口");
        var dragCom = (System.Runtime.InteropServices.ComTypes.IDataObject)System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(dragComPtr);
        var descriptorQuery = new System.Runtime.InteropServices.ComTypes.FORMATETC
        {
            cfFormat = (short)RemoteClient::RemoteFiles.Desktop.RemoteFileDataObject.DescriptorFormatId,
            dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL
        };
        if (dragCom.QueryGetData(ref descriptorQuery) != 0) throw new Exception("COM 数据对象不支持文件描述格式");
        System.Runtime.InteropServices.Marshal.Release(dragComPtr);
        Console.WriteLine("通过：拖出数据对象可跨 COM 边界访问");
        Console.WriteLine("通过：拖出时生成远程文件描述");
        grid.UpdateLayout(); grid.SelectedIndex = 0;
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
        grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = row });
        await WaitAsync(() => client.OwnedWindows.OfType<TextViewer>().Any());
        var textWindow = client.OwnedWindows.OfType<TextViewer>().Single();
        string updatedText = "{\r\n  \"值\": 2,\r\n  \"备注\": \"值\"\r\n}";
        textWindow.Editor.Text = updatedText;
        textWindow.Editor.CaretIndex = updatedText.IndexOf("备注", StringComparison.Ordinal);
        await FlushAsync(textWindow);
        if (FindTextBlock(textWindow, "第 3 行，第 4 列") is null
            || FindTextBlock(textWindow, "有未保存修改") is null
            || !FindTextBlocks(textWindow).Any(text => text.Text.Contains("UTF", StringComparison.OrdinalIgnoreCase)))
            throw new Exception("文本状态栏应同时显示行列、编码及未保存状态：" +
                string.Join(" | ", FindTextBlocks(textWindow).Where(text => text.IsVisible).Select(text => text.Text)));
        var wordWrap = FindDescendant<CheckBox>(textWindow) ?? throw new Exception("缺少自动换行");
        wordWrap.IsChecked = true;
        await FlushAsync(textWindow);
        if (textWindow.Editor.TextWrapping != TextWrapping.Wrap || FindTextBlock(textWindow, "第 3 行，第 4 列") is null)
            throw new Exception("自动换行应保留逻辑行列");
        wordWrap.IsChecked = false;

        FindButtonByContent(textWindow, "查找")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await FlushAsync(textWindow);
        if (FindDescendant<TextBox>(textWindow) is not { IsVisible: true } findInput
            || System.Windows.Automation.AutomationProperties.GetName(findInput) != "查找文本")
            throw new Exception("查找按钮应显示查找输入框");
        findInput.Text = "值";
        if (FindTextBlock(textWindow, "1 / 2") is null) throw new Exception("查找应显示匹配序号与总数");
        FindButton(textWindow, "下一处 (Enter)")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (FindTextBlock(textWindow, "2 / 2") is null) throw new Exception("下一处应更新匹配序号");
        FindButton(textWindow, "关闭查找 (Esc)")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        async Task RespondToTextClose(TextViewer viewer, string choice)
        {
            var reply = viewer.Dispatcher.InvokeAsync(() =>
            {
                var confirmation = viewer.OwnedWindows.Cast<Window>().Single(window => window.IsVisible);
                try
                {
                    foreach (string action in new[] { "保存", "放弃", "取消" })
                        if (FindButtonByContent(confirmation, action) is null) throw new Exception("关闭提示缺少操作：" + action);
                    if (choice == "取消") confirmation.DialogResult = false;
                    else FindButtonByContent(confirmation, choice)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally { if (confirmation.IsVisible) confirmation.DialogResult = false; }
            });
            viewer.Close();
            await reply;
        }

        await RespondToTextClose(textWindow, "取消");
        if (!textWindow.IsVisible || textWindow.Editor.Text != updatedText) throw new Exception("取消关闭应保留文本修改");
        await RespondToTextClose(textWindow, "保存");
        await WaitAsync(() => !textWindow.IsVisible);
        string editedFile = Path.Combine(root, "文本", "编辑.json");
        if (await File.ReadAllTextAsync(editedFile) != updatedText) throw new Exception("关闭前保存内容未落盘");
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(item => item.Name == "编辑.json"));
        var discardWindow = client.OwnedWindows.OfType<TextViewer>().Single();
        discardWindow.Editor.Text = "放弃这次修改";
        await RespondToTextClose(discardWindow, "放弃");
        if (discardWindow.IsVisible || await File.ReadAllTextAsync(editedFile) != updatedText)
            throw new Exception("放弃修改应关闭窗口并保留服务端原内容");
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(item => item.Name == "编辑.json"));
        var conflictWindow = client.OwnedWindows.OfType<TextViewer>().Single();
        const string localDraft = "{\"值\":3}";
        const string externalEdit = "{\"值\":4}";
        conflictWindow.Editor.Text = localDraft;
        await File.WriteAllTextAsync(editedFile, externalEdit);
        await RespondToTextClose(conflictWindow, "保存");
        await WaitAsync(() => FindTextBlocks(conflictWindow).Any(text => text.Text.StartsWith("保存失败")));
        if (!conflictWindow.IsVisible || conflictWindow.Editor.IsReadOnly || conflictWindow.Editor.Text != localDraft
            || await File.ReadAllTextAsync(editedFile) != externalEdit)
            throw new Exception("保存发生冲突时应保留本地编辑和服务端文件");
        await RespondToTextClose(conflictWindow, "放弃");
        Console.WriteLine("通过：文本状态栏、查找和换行，保存、放弃、取消及保存冲突处理");
        // 使用接近实际日志大小的文件验证等待提示和滚动。
        string lineSuffix = new('x', 310);
        string longText = string.Join("\n", Enumerable.Range(1, 25_000).Select(i => $"line {i} {lineSuffix}"));
        await File.WriteAllTextAsync(Path.Combine(root, "文本", "long.txt"), longText);
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "文本"));
        copyPath.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Clipboard.GetText() != expectedPath + "/文本") throw new Exception("进入子目录后复制的路径未更新");
        Clipboard.Clear();
        var textBusyIndicator = (Border)browser.FindName("BusyIndicator");
        var textBusyMessage = (TextBlock)browser.FindName("BusyText");
        var busyMessageProperty = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        bool showedBeforeViewer = false;
        void ObserveTextLoading(object? sender, EventArgs args)
        {
            if (textBusyMessage.Text != "正在准备文本查看器…") return;
            _ = browser.Dispatcher.InvokeAsync(() =>
            {
                showedBeforeViewer = textBusyIndicator.IsVisible && !client.OwnedWindows.OfType<TextViewer>().Any();
            }, System.Windows.Threading.DispatcherPriority.Render);
        }
        busyMessageProperty.AddValueChanged(textBusyMessage, ObserveTextLoading);
        try
        {
            await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "long.txt"));
        }
        finally { busyMessageProperty.RemoveValueChanged(textBusyMessage, ObserveTextLoading); }
        if (!showedBeforeViewer || textBusyIndicator.IsVisible)
            throw new Exception("打开大文本时应先显示等待提示，查看器打开后应隐藏");
        Console.WriteLine("通过：打开大文本时等待提示先于查看器显示，打开后隐藏");
        var longWindow = client.OwnedWindows.OfType<TextViewer>().Last();
        await Task.Delay(500);
        var longScroll = FindDescendant<ScrollViewer>(longWindow.Editor) ?? throw new Exception("缺少文本滚动视图");
        var textSlider = FindDescendant<Slider>(longWindow) ?? throw new Exception("缺少文本滑块");
        textSlider.ApplyTemplate();
        var textTrack = (System.Windows.Controls.Primitives.Track)textSlider.Template.FindName("PART_Track", textSlider);
        textTrack.Thumb.ApplyTemplate();
        if (textTrack.Thumb.Template.FindName("ThumbBody", textTrack.Thumb) is not Border textThumb
            || textThumb.Width is not (3 or 5) || textTrack.Thumb.ActualHeight < 24)
            throw new Exception("长文本应使用通用细滑块，并保留足够的可拖动长度");
        textTrack.Thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0, 60)
            { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        await WaitAsync(() => longScroll.VerticalOffset > 0);
        textSlider.Value = 0;
        await WaitAsync(() => longScroll.VerticalOffset == 0);
        double beforeWheel = longScroll.VerticalOffset;
        longWindow.Editor.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        await Task.Delay(400);
        double afterWheel = longScroll.VerticalOffset;
        Console.WriteLine($"滚轮步长：{beforeWheel} -> {afterWheel}");
        if (afterWheel - beforeWheel < 10) throw new Exception("滚轮滚动距离过小：" + (afterWheel - beforeWheel));
        longWindow.Close();
        grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(client), 0, Key.Back) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        await WaitAsync(() => grid.Items.Count == 4 && ((Button)client.FindName("ConnectButton")).IsEnabled);
        Console.WriteLine("通过：文件列表退格键返回上一级");
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        await CheckImageViewerAsync(client, browser, grid, root, port);
        byte[] sampleImage = await File.ReadAllBytesAsync(Path.Combine(root, "early.png"));
        await ArchiveUiAsync(browser, server, root, temp);
        string sortRoot = Path.Combine(root, "排序测试");
        Directory.CreateDirectory(sortRoot);
        foreach (string name in new[] { "10", "2", "1" }) Directory.CreateDirectory(Path.Combine(sortRoot, name));
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        var sortFolder = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "排序测试");
        await browser.OpenAsync(sortFolder);
        if (!grid.Items.Cast<RemoteEntry>().Select(e => e.Name).SequenceEqual(new[] { "1", "2", "10" }))
            throw new Exception("进入文件夹后未按名称自然升序排列：" + string.Join(",", grid.Items.Cast<RemoteEntry>().Select(e => e.Name)) + "；方向：" + grid.Columns[0].SortDirection);
        await browser.OpenAsync(sortFolder);
        if (!grid.Items.Cast<RemoteEntry>().Select(e => e.Name).SequenceEqual(new[] { "1", "2", "10" }))
            throw new Exception("重新加载目录后未保持名称自然升序");
        Console.WriteLine("通过：进入和重新加载文件夹时默认按名称自然升序");
        string scrollRoot = Path.Combine(root, "滚动测试");
        Directory.CreateDirectory(scrollRoot);
        foreach (string name in Enumerable.Range(1, 60).Select(i => i.ToString("D2"))) Directory.CreateDirectory(Path.Combine(scrollRoot, name));
        Directory.CreateDirectory(Path.Combine(scrollRoot, "大目录"));
        foreach (string name in Enumerable.Range(1, 60).Select(i => i.ToString("D2"))) Directory.CreateDirectory(Path.Combine(scrollRoot, "大目录", name));
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "滚动测试"));
        await FlushAsync(browser);
        grid.UpdateLayout();
        var scroll = FindScrollViewer(grid) ?? throw new Exception("未找到文件列表滚动条");
        if (scroll.ScrollableHeight <= 0) throw new Exception("测试目录不足以产生滚动条");
        scroll.ScrollToBottom();
        await WaitAsync(() => scroll.VerticalOffset > 0);
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "大目录"));
        await FlushAsync(browser);
        await WaitAsync(() => scroll.VerticalOffset == 0);
        grid.UpdateLayout();
        if (scroll.ScrollableHeight <= 0) throw new Exception("切换后的目录不足以产生滚动条");
        scroll.ScrollToBottom();
        await WaitAsync(() => scroll.VerticalOffset > 0);
        var scrollNode = ((TreeViewItem)tree.Items[0]).Items.Cast<TreeViewItem>().Single(n => ((RemoteEntry)n.Tag).Name == "滚动测试");
        scrollNode.IsExpanded = true;
        await WaitAsync(() => scrollNode.Items.Count > 50);
        await FlushAsync(tree);
        var sharedRoot = (TreeViewItem)tree.Items[0];
        var rootHeading = (FrameworkElement)sharedRoot.Template.FindName("PART_Header", sharedRoot);
        double headingTop = rootHeading.TranslatePoint(new Point(), tree).Y;
        var directoryScroll = FindDescendant<ScrollViewer>(tree) ?? throw new Exception("缺少目录树滚动容器");
        var directoryBar = FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(directoryScroll)
            ?? throw new Exception("缺少目录树滚动条");
        Console.WriteLine($"目录滚动状态：extent={directoryScroll.ExtentHeight}, viewport={directoryScroll.ViewportHeight}, scrollable={directoryScroll.ScrollableHeight}, bar={directoryBar.Visibility}, height={directoryBar.ActualHeight}");
        if (directoryScroll.ScrollableHeight <= 0 || !directoryBar.IsVisible)
            throw new Exception("目录内容超过窗口高度后必须显示滚动条");
        directoryScroll.ScrollToBottom();
        await FlushAsync(tree);
        if (directoryScroll.VerticalOffset <= 0) throw new Exception("目录树滚动条无法滚动");
        directoryScroll.ScrollToTop();
        await FlushAsync(tree);
        directoryScroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
        await FlushAsync(tree);
        if (directoryScroll.VerticalOffset <= 0) throw new Exception("目录树滚轮无法滚动");
        var directoryTrack = (System.Windows.Controls.Primitives.Track)directoryBar.Template.FindName("PART_Track", directoryBar);
        directoryTrack.Thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0, 10000)
            { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        await FlushAsync(tree);
        if (Math.Abs(directoryScroll.VerticalOffset - directoryScroll.ScrollableHeight) > 1)
            throw new Exception("目录树拖动滚动条无法到达底部");
        if (Math.Abs(rootHeading.TranslatePoint(new Point(), tree).Y - headingTop) > 1 ||
            directoryScroll.TranslatePoint(new Point(), tree).Y < headingTop + rootHeading.ActualHeight)
            throw new Exception("滚动子目录时共享目录标题应固定在滚动区域上方");
        SaveSidebarPreview((FrameworkElement)browser.FindName("SidebarPane"), "scrolled");
        Console.WriteLine("通过：共享目录固定，子目录滚轮和滑块滚动生效");
        scrollNode.IsSelected = true;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count > 1);
        await FlushAsync(browser);
        await WaitAsync(() => scroll.VerticalOffset == 0);
        Console.WriteLine("通过：切换目录和返回上一级后文件列表回到顶部");
        scrollNode.ApplyTemplate();
        var selectedRow = (Border)scrollNode.Template.FindName("Bd", scrollNode);
        var treeArrow = (FrameworkElement)scrollNode.Template.FindName("Expander", scrollNode);
        var arrowPosition = treeArrow.TransformToAncestor(selectedRow).Transform(new Point());
        if (Grid.GetColumnSpan(selectedRow) != 2 || arrowPosition.X < 0
            || arrowPosition.X + treeArrow.ActualWidth > selectedRow.ActualWidth
            || selectedRow.CornerRadius.TopLeft != 4)
            throw new Exception("目录选中背景应包含展开箭头并使用圆角");
        var overviewScroll = (ScrollViewer)NgPart(browser, "NgOverviewScroll");
        if (overviewScroll.FocusVisualStyle is not null || !overviewScroll.Focusable)
            throw new Exception("进度容器应隐藏外围焦点虚线并保留键盘滚动能力");
        var browserScrollBar = FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(grid)
            ?? throw new Exception("缺少资源管理器滚动条");
        browserScrollBar.ApplyTemplate();
        var browserTrack = (System.Windows.Controls.Primitives.Track)browserScrollBar.Template.FindName("PART_Track", browserScrollBar);
        browserTrack.Thumb.ApplyTemplate();
        var thumbBody = browserTrack.Thumb.Template.FindName("ThumbBody", browserTrack.Thumb) as Border;
        if (thumbBody is null || thumbBody.Opacity >= 1 || browserScrollBar.Width != 12)
            throw new Exception("运行时未应用资源管理器细滑块模板");
        Console.WriteLine($"滑块宽度：列表设定={thumbBody.Width}, 实际={thumbBody.ActualWidth}, 目录设定={((Border)directoryTrack.Thumb.Template.FindName("ThumbBody", directoryTrack.Thumb)).Width}");
        if (thumbBody.Width is not (3 or 5))
            throw new Exception("资源管理器滚动滑块可见宽度应为 3 到 5 个逻辑像素");
        var directoryThumbBody = directoryTrack.Thumb.Template.FindName("ThumbBody", directoryTrack.Thumb) as Border;
        if (directoryThumbBody is null || directoryThumbBody.Width is not (3 or 5))
            throw new Exception("目录树与文件列表应使用相同的细滑块宽度");
        Console.WriteLine("通过：运行时目录高亮覆盖箭头，进度容器无外围焦点框，滚动条使用细滑块模板");
        // 树节点点击切回上级后，树的选中项必须停在当前目录，否则左右两边会指向不同位置。
        if (SelectedTreeEntry(tree) is not { } followedBack || followedBack.Path != "滚动测试")
            throw new Exception("点击树节点切回上级后，树选中项未跟随当前目录：" + (SelectedTreeEntry(tree)?.Path ?? "(无选中)"));
        var bigFolder = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "大目录");
        await browser.OpenAsync(bigFolder);
        await FlushAsync(browser);
        // 通过列表进入尚未展开的子目录时，树要逐级展开并选中该目录。
        if (SelectedTreeEntry(tree) is not { } followedDeep || followedDeep.Path != "滚动测试/大目录")
            throw new Exception("进入子目录后，树选中项未跟随当前目录：" + (SelectedTreeEntry(tree)?.Path ?? "(无选中)"));
        Console.WriteLine("通过：列表导航后目录树逐级展开并跟随当前目录");
        grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(client), 0, Key.Back) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        try { await WaitAsync(() => !browser.IsBusy && grid.SelectedItem is RemoteEntry { Name: "大目录" }); }
        catch (OperationCanceledException)
        {
            throw new Exception($"返回上一级未选中大目录；busy={browser.IsBusy}，selected={(grid.SelectedItem as RemoteEntry)?.Name ?? "(null)"}，items={grid.Items.Count}");
        }
        await FlushAsync(browser);
        grid.UpdateLayout();
        var backScroll = FindScrollViewer(grid) ?? throw new Exception("未找到文件列表滚动条");
        if (backScroll.VerticalOffset <= 0) throw new Exception("返回上一级后未定位到刚才的文件夹");
        Console.WriteLine("通过：返回上一级定位到刚才所在文件夹");
        string pageRoot = Path.Combine(root, "分页测试");
        Directory.CreateDirectory(pageRoot);
        for (int i = 2; i < 620; i++) await File.WriteAllTextAsync(Path.Combine(pageRoot, i + ".txt"), "");
        await File.WriteAllBytesAsync(Path.Combine(pageRoot, "1.png"), sampleImage);
        await File.WriteAllBytesAsync(Path.Combine(pageRoot, "620.png"), sampleImage);
        File.SetCreationTimeUtc(Path.Combine(pageRoot, "1.png"), DateTime.UtcNow.AddDays(-1));
        await browser.ConnectAsync(new RemoteFileClient("127.0.0.1", port));
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "分页测试"));
        await FlushAsync(browser);
        if (grid.Items.Count != 500) throw new Exception("首屏未按 500 条分页加载：" + grid.Items.Count);
        if (selectionText.Text != "620 项") throw new Exception("分页目录应显示完整总数：" + selectionText.Text);
        var selectAll = typeof(ClientBrowser).GetMethod("SelectAllAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) ?? throw new Exception("找不到全选方法");
        await (Task)selectAll.Invoke(browser, null)!;
        await WaitAsync(() => grid.SelectedItems.Count == 620 && grid.Items.Count == 620);
        grid.SelectedItems.Clear();
        Console.WriteLine("通过：Ctrl+A 会先加载全部条目再全选");
        ((TreeViewItem)tree.Items[0]).IsSelected = true;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count > 1);
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "分页测试"));
        await FlushAsync(browser);
        if (grid.Items.Count != 500) throw new Exception("滚动前重新进入目录应只加载分页首屏");
        var pageScroll = FindScrollViewer(grid) ?? throw new Exception("未找到文件列表滚动条");
        if (pageScroll.VerticalOffset != 0) throw new Exception($"重新进入分页目录必须从顶部开始，实际偏移 {pageScroll.VerticalOffset}");
        pageScroll.ScrollToBottom();
        await WaitAsync(() => grid.Items.Count == 620);
        if (selectionText.Text != "620 项") throw new Exception("滚动加载完成后计数错误：" + selectionText.Text);
        Console.WriteLine("通过：大目录按 500 条分页并在滚动到底部时加载更多");
        ((TreeViewItem)tree.Items[0]).IsSelected = true;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count > 1);
        await browser.OpenAsync(grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "分页测试"));
        await FlushAsync(browser);
        if (grid.Items.Count != 500) throw new Exception("重新进入目录后未回到分页首屏");
        var sizeHeader = FindHeader(grid, "大小") ?? throw new Exception("找不到大小列标题");
        var sortClick = typeof(System.Windows.Controls.Primitives.DataGridColumnHeader).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        sortClick.Invoke(sizeHeader, null);
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count == 620);
        Console.WriteLine("通过：分页状态下切换排序会先加载全部条目");
        var parent = FindButton(browser, "返回上一级目录") ?? throw new Exception("找不到上一级目录按钮");
        parent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => !browser.IsBusy && grid.SelectedItem is RemoteEntry { Name: "分页测试" });
        await browser.OpenAsync((RemoteEntry)grid.SelectedItem);
        await FlushAsync(grid);
        if (grid.Items.Cast<RemoteEntry>().Any(item => item.Name == "620.png")) throw new Exception("目标图片应尚未载入列表");
        var firstImage = grid.Items.Cast<RemoteEntry>().Single(item => item.Name == "1.png");
        grid.SelectedItem = firstImage;
        grid.ScrollIntoView(firstImage);
        grid.UpdateLayout();
        var firstImageRow = (DataGridRow?)grid.ItemContainerGenerator.ContainerFromItem(firstImage)
            ?? throw new Exception("找不到用于双击的图片行");
        grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = Control.MouseDoubleClickEvent, Source = firstImageRow });
        await WaitAsync(() => !browser.IsBusy && client.OwnedWindows.OfType<ImageViewer>().Any());
        var pagedViewer = client.OwnedWindows.OfType<ImageViewer>().Single();
        await WaitAsync(() => FindButton(pagedViewer, "下一张图片") is { IsEnabled: true });
        (FindButton(pagedViewer, "下一张图片")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => pagedViewer.CurrentPath == "分页测试/620.png");
        pagedViewer.Close();
        await WaitAsync(() => grid.SelectedItem is RemoteEntry { Name: "620.png" } && pageScroll.VerticalOffset > 0);
        await browser.OpenAsync((RemoteEntry)grid.SelectedItem);
        pagedViewer = client.OwnedWindows.OfType<ImageViewer>().Single();
        parent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => !browser.IsBusy && grid.SelectedItem is RemoteEntry { Name: "分页测试" });
        pagedViewer.Close();
        await FlushAsync(grid);
        if (grid.SelectedItem is not RemoteEntry { Name: "分页测试" }) throw new Exception("切换目录后关窗不应改变当前列表选择");
        Console.WriteLine("通过：关窗后自动加载分页，选中并滚动到最后查看的图片");
        var execute = typeof(ClientBrowser).GetMethod("ExecuteAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new[] { typeof(Func<CancellationToken, Task>), typeof(bool) }, null) ?? throw new Exception("找不到可取消操作入口");
        var busyIndicator = (Border)browser.FindName("BusyIndicator");
        bool fastIndicatorShown = false;
        DependencyPropertyChangedEventHandler watchIndicator = (_, e) => fastIndicatorShown |= e.NewValue is true;
        busyIndicator.IsVisibleChanged += watchIndicator;
        try
        {
            await (Task)execute.Invoke(browser, [new Func<CancellationToken, Task>(async _ => await Task.Yield()), false])!;
            await Task.Delay(300);
        }
        finally { busyIndicator.IsVisibleChanged -= watchIndicator; }
        if (fastIndicatorShown || busyIndicator.IsVisible) throw new Exception("短操作结束后不应闪现等待提示");
        var slow = (Task)execute.Invoke(browser, new object[]
        {
            new Func<CancellationToken, Task>(async token => await Task.Delay(5000, token)), true
        })!;
        var cancelButton = (Button)browser.FindName("CancelButton");
        if (busyIndicator.IsVisible) throw new Exception("慢操作开始时应先延迟显示等待提示");
        await WaitAsync(() => cancelButton.IsVisible);
        tree.UpdateLayout();
        var busyTreeRoot = (TreeViewItem)tree.Items[0];
        var busyTreeChild = busyTreeRoot.Items.OfType<TreeViewItem>().First();
        if (tree.IsEnabled || busyTreeRoot.Opacity != 1 || busyTreeChild.Opacity != 1)
            throw new Exception("操作期间目录树应暂停交互，父子节点应保持正常透明度");
        var treeSurface = tree.Template.FindName("TreeSurface", tree) as Border;
        if (treeSurface is null || !Equals(treeSurface.Background, tree.Background))
            throw new Exception("操作期间目录树应保留原底色");
        if (!((Border)browser.FindName("PathBar")).IsAncestorOf(busyIndicator))
            throw new Exception("慢操作应在路径栏内显示轻量等待提示");
        cancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await slow;
        if (((TextBlock)browser.FindName("StatusText")).Text != "已取消" || browser.IsBusy || busyIndicator.IsVisible || cancelButton.Visibility != Visibility.Collapsed)
            throw new Exception("取消后状态或界面未恢复");
        Console.WriteLine("通过：短操作不闪现等待提示，长操作延迟提示并可取消");
        // 过滤只作用于右侧列表，目录树必须保持完整；重新加载根目录时同样如此。
        var service = (RemoteFileService)typeof(ServerWindow).GetField("service", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(server)!;
        service.ListFilter = (_, _, items) => Task.FromResult(new RemoteFilterResult(items.Where(e => e.Name != "文本").ToArray()));
        var filterField = typeof(ClientBrowser).GetField("listFilter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        filterField.SetValue(browser, "测试");
        var navigate = typeof(ClientBrowser).GetMethod("NavigateAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new[] { typeof(string), typeof(bool), typeof(CancellationToken), typeof(bool) }, null)!;
        await (Task)navigate.Invoke(browser, ["", true, CancellationToken.None, false])!;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Count > 0);
        if (grid.Items.Cast<RemoteEntry>().Any(e => e.Name == "文本")) throw new Exception("过滤未作用于右侧列表");
        var treeRootNode = (TreeViewItem)tree.Items[0];
        if (!treeRootNode.Items.Cast<TreeViewItem>().Any(n => ((RemoteEntry)n.Tag).Name == "文本"))
            throw new Exception("过滤时目录树丢失了未过滤的文件夹");
        Console.WriteLine("通过：过滤只影响右侧列表，目录树保持完整");
        service.ListFilter = null; filterField.SetValue(browser, null);
        await (Task)navigate.Invoke(browser, ["", true, CancellationToken.None, false])!;
        await WaitAsync(() => !browser.IsBusy && grid.Items.Cast<RemoteEntry>().Any(e => e.Name == "文本"));
        string draggedLocal = Path.Combine(temp, "拖入测试.txt");
        await File.WriteAllTextAsync(draggedLocal, "拖入内容");
        var dropData = new DataObject(DataFormats.FileDrop, new[] { draggedLocal });
        var dropArgs = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            new object[] { dropData, DragDropKeyStates.None, DragDropEffects.Copy, browser, new Point(10, 10) }, null)!;
        dropArgs.RoutedEvent = DragDrop.DropEvent;
        ((FrameworkElement)browser.FindName("FileArea")).RaiseEvent(dropArgs);
        await WaitAsync(() => !browser.IsBusy && grid.Items.Cast<RemoteEntry>().Any(e => e.Name == "拖入测试.txt"));
        if (await File.ReadAllTextAsync(Path.Combine(root, "拖入测试.txt")) != "拖入内容") throw new Exception("拖入文件未上传到当前目录");
        Console.WriteLine("通过：从本地拖入文件上传到当前目录");
        string dragFolder = Path.Combine(temp, "拖入文件夹");
        Directory.CreateDirectory(dragFolder);
        await File.WriteAllTextAsync(Path.Combine(dragFolder, "子文件.txt"), "子内容");
        var folderDropData = new DataObject(DataFormats.FileDrop, new[] { dragFolder });
        var folderDropArgs = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            new object[] { folderDropData, DragDropKeyStates.None, DragDropEffects.Copy, browser, new Point(10, 10) }, null)!;
        folderDropArgs.RoutedEvent = DragDrop.DropEvent;
        ((FrameworkElement)browser.FindName("FileArea")).RaiseEvent(folderDropArgs);
        await WaitAsync(() => !browser.IsBusy && grid.Items.Cast<RemoteEntry>().Any(e => e.Name == "拖入文件夹"));
        if (await File.ReadAllTextAsync(Path.Combine(root, "拖入文件夹", "子文件.txt")) != "子内容") throw new Exception("拖入文件夹未保留子文件");
        Console.WriteLine("通过：从本地拖入文件夹并保留子文件");
        // 静默更新提示：平时隐藏，服务端有更新时显示蓝色徽标。
        var updateBadge = (Button)client.FindName("UpdateBadge");
        if (updateBadge.Visibility != Visibility.Collapsed) throw new Exception("服务端没有更新时不应显示更新提示");
        string updateRoot = Path.Combine(temp, "remote-ui-updates");
        Directory.CreateDirectory(updateRoot);
        byte[] updateBytes = System.Text.Encoding.UTF8.GetBytes("update-package");
        await File.WriteAllBytesAsync(Path.Combine(updateRoot, "client.zip"), updateBytes);
        string updateHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(updateBytes));
        string updateNotes = "第一行更新说明\r\n" + new string('长', 200) + "\n最后一行";
        await using (var updateService = new RemoteFileService(root) { UpdateDirectory = updateRoot })
        {
            var updateProbe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            updateProbe.Start(); int updatePort = ((System.Net.IPEndPoint)updateProbe.LocalEndpoint).Port; updateProbe.Stop();
            updateService.Start(updatePort);
            var updateClient = new ClientWindow(Path.Combine(temp, "remote-client-update.json")); Prepare(updateClient); updateClient.Show();
            ((TextBox)updateClient.FindName("EndpointBox")).Text = $"127.0.0.1:{updatePort}";
            Click(updateClient, "ConnectButton");
            await WaitAsync(() => updateClient.FindName("Browser") is not null
                && ((TextBlock)updateClient.FindName("StatusText")).Text.StartsWith("已连接"));
            if (((Button)updateClient.FindName("UpdateBadge")).Visibility != Visibility.Collapsed)
                throw new Exception("尚未发布更新时不应显示更新提示");
            // 连接保持不动，服务端后来才发布清单；客户端应通过定时探测自动出现更新提示。
            await File.WriteAllTextAsync(Path.Combine(updateRoot, "manifest.json"),
                JsonSerializer.Serialize(new { version = "9.9.9", file = "client.zip", sha256 = updateHash, notes = updateNotes }));
            await WaitAsync(() => ((Button)updateClient.FindName("UpdateBadge")).Visibility == Visibility.Visible);
            var shownBadge = (Button)updateClient.FindName("UpdateBadge");
            if (shownBadge.IsVisible) throw new Exception("更新下载入口应收在设置内");
            Click(updateClient, "SettingsButton");
            await FlushAsync(updateClient);
            var checkButton = (Button)updateClient.FindName("CheckUpdatesButton");
            var publishButton = (Button)updateClient.FindName("PublishButton");
            var menuSurface = (FrameworkElement)((System.Windows.Controls.Primitives.Popup)updateClient.FindName("SettingsPopup")).Child;
            var downloadAt = shownBadge.TranslatePoint(new Point(), menuSurface);
            var checkAt = checkButton.TranslatePoint(new Point(), menuSurface);
            if (!shownBadge.IsVisible || downloadAt.X < checkAt.X + checkButton.ActualWidth - 1 ||
                Math.Abs(downloadAt.Y - checkAt.Y) > 1 ||
                (publishButton.IsVisible && publishButton.TranslatePoint(new Point(), menuSurface).Y >= checkAt.Y))
                throw new Exception("设置中下载应在检查更新右侧，发布应在检查更新上方");
            SaveSidebarPreview(menuSurface, "settings-update");
            if (shownBadge.ToolTip is not ToolTip { Content: TextBlock updateText } tip
                || !updateText.Text.Contains("9.9.9") || !updateText.Text.EndsWith(updateNotes, StringComparison.Ordinal)
                || updateText.TextWrapping != TextWrapping.Wrap)
                throw new Exception("更新提示应显示版本、保留说明的原始换行并自动折行");
            updateText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var popupSize = new Size(updateText.DesiredSize.Width + 14, updateText.DesiredSize.Height + 10);
            var targetSize = new Size(shownBadge.ActualWidth, shownBadge.ActualHeight);
            if (updateText.DesiredSize.Width > 400 || tip.CustomPopupPlacementCallback?.Invoke(popupSize, targetSize, default).First().Point.X + popupSize.Width != targetSize.Width)
                throw new Exception("更新提示应限制宽度，并将右边缘对齐更新按钮");
            if (shownBadge.Content is not System.Windows.Shapes.Path) throw new Exception("更新提示应使用图标而不是文字");
            await FlushAsync(updateClient);
            var themeGlyph = (System.Windows.Shapes.Path)updateClient.FindName("ThemeIcon");
            var logsButton = (Button)updateClient.FindName("LogsButton");
            var logsGlyph = (System.Windows.Shapes.Path)logsButton.Content;
            var reportButton = FindButton(updateClient, "标注报表") ?? throw new Exception("缺少标注报表按钮");
            var toolbarThemeButton = (Button)updateClient.FindName("ThemeButton");
            if (reportButton.Content is not Image { Source: System.Windows.Media.DrawingImage, ActualWidth: 16, ActualHeight: 16 }
                || !logsButton.IsVisible || !toolbarThemeButton.IsVisible
                || toolbarThemeButton.Content is not System.Windows.Shapes.Path
                || !ReferenceEquals(reportButton.Style, toolbarThemeButton.Style)
                || !ReferenceEquals(logsButton.Style, toolbarThemeButton.Style)
                || reportButton.ActualWidth < 32 || Math.Abs(reportButton.ActualHeight - 28) > 0.5
                || logsButton.ActualHeight < 32 || toolbarThemeButton.ActualHeight < 32)
                throw new Exception("报表应使用 28 DIP 紧凑导航行，主题和日志应保留 32 DIP 菜单热区");
            double iconSize = (double)updateClient.FindResource("IconCanvasSize");
            foreach (var glyph in new[] { themeGlyph, logsGlyph })
            {
                Console.WriteLine($"工具栏图标尺寸：{glyph.Name}，容器 {glyph.ActualWidth} × {glyph.ActualHeight}，图形 {glyph.RenderedGeometry.Bounds}");
                if (Math.Abs(glyph.ActualWidth - iconSize) > 0.01 || Math.Abs(glyph.ActualHeight - iconSize) > 0.01
                    || glyph.RenderedGeometry.Bounds.IsEmpty || glyph.RenderedGeometry.Bounds.Width > iconSize
                    || glyph.RenderedGeometry.Bounds.Height > iconSize)
                    throw new Exception($"实际窗口中的报表、主题与日志图标应适配 {iconSize} 个逻辑像素的统一画布");
            }
            ((System.Windows.Controls.Primitives.Popup)updateClient.FindName("SettingsPopup")).IsOpen = false;
            if (Environment.GetEnvironmentVariable("FILETRANSFER_TOOLBAR_PREVIEW") is { Length: > 0 } previewPath)
            {
                var content = (FrameworkElement)updateClient.Content;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth * 1.5),
                    (int)Math.Ceiling(content.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(bitmap,
                    new Int32Rect(0, 0, bitmap.PixelWidth, Math.Min(120, bitmap.PixelHeight)))));
                using var output = File.Create(previewPath);
                encoder.Save(output);
            }
            await CloseAsync(updateClient);
        }
        Console.WriteLine("通过：静默检查更新并在有新版本时显示蓝色提示");
        // 夜间模式：图标按钮切换主题，颜色立即变化，再切回。
        var themeButton = (Button)client.FindName("ThemeButton");
        if (themeButton.Content is not System.Windows.Shapes.Path) throw new Exception("夜间模式按钮应使用图标");
        var lightCanvas = ((SolidColorBrush)client.FindResource("CanvasBrush")).Color;
        if (((System.Windows.Shapes.Path)client.FindName("ThemeIcon")).Stroke is null) throw new Exception("夜间模式图标未设置描边颜色");
        themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await FlushAsync(client);
        var darkCanvas = ((SolidColorBrush)client.Background).Color;
        if (darkCanvas == lightCanvas) throw new Exception("切换夜间模式后背景色未变化");
        if (client.Background is not SolidColorBrush darkBackground || darkBackground.Color != darkCanvas)
            throw new Exception("窗口背景未跟随夜间模式刷新");
        if (((System.Windows.Shapes.Path)client.FindName("ThemeIcon")).Data is null) throw new Exception("夜间模式图标未设置");
        themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await FlushAsync(client);
        if (((SolidColorBrush)client.Background).Color != lightCanvas) throw new Exception("切回日间模式后背景色未恢复");
        Console.WriteLine("通过：夜间模式图标按钮切换即时生效并可恢复");
        int rootCount = Directory.GetFileSystemEntries(root).Length;
        await CloseAsync(client);
        Click(server, "StopButton");
        await WaitAsync(() => ((Button)server.FindName("StartButton")).IsEnabled);
        Click(server, "StartButton");
        await WaitAsync(() => ((DataGrid)serverBrowser.FindName("FileGrid")).Items.Count == rootCount);
        await CloseAsync(server);
        Console.WriteLine("通过：新文件管理服务停止、重新启动与窗口关闭");
    }
    private static async Task ArchiveUiAsync(ClientBrowser browser, ServerWindow server, string root, string temp)
    {
        var tree = (TreeView)browser.FindName("FolderTree");
        var grid = (DataGrid)browser.FindName("FileGrid");
        var rootNode = (TreeViewItem)tree.Items[0];
        var folder = rootNode.Items.Cast<TreeViewItem>().Single(n => ((RemoteEntry)n.Tag).Name == "文本");
        OpenContext(folder);
        var folderMenu = folder.ContextMenu?.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray() ?? [];
        if (!folderMenu.SequenceEqual(new[] { "复制" })) throw new Exception("普通目录树节点右键应只显示复制");
        await browser.CopyToClipboardAsync((RemoteEntry)folder.Tag);
        var firstDrop = Clipboard.GetDataObject()?.GetData(DataFormats.FileDrop) as string[];
        if (firstDrop is null || firstDrop.Length != 1) throw new Exception("剪贴板未包含复制内容");
        string firstSession = Path.GetDirectoryName(firstDrop[0])!;
        // 多选复制：两个条目应在剪贴板中各自成为独立项。
        if (grid.SelectionMode != DataGridSelectionMode.Extended) throw new Exception("文件列表未启用多选");
        var ignoredEntry = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "ignored.dat");
        await browser.CopyToClipboardAsync(new[] { (RemoteEntry)folder.Tag, ignoredEntry });
        if (Directory.Exists(firstSession)) throw new Exception("再次复制时未清理上一次的剪贴板临时目录");
        if (!((TextBlock)browser.FindName("StatusText")).Text.Contains("已复制")) throw new Exception("复制后状态提示错误");
        var dropped = Clipboard.GetDataObject()?.GetData(DataFormats.FileDrop) as string[];
        if (dropped is null || dropped.Length != 2 || !dropped.Any(p => File.Exists(Path.Combine(p, "编辑.json"))) || !dropped.Any(p => Path.GetFileName(p) == "ignored.dat"))
            throw new Exception("剪贴板未包含多选复制的内容");
        Clipboard.Clear();
        // 测试结束后清理本次进程的剪贴板目录，避免留在本机 LocalAppData。
        try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(dropped[0])!)!, true); } catch (Exception ex) { Console.WriteLine("清理测试剪贴板目录失败：" + ex.Message); }
        if (File.Exists(Path.Combine(root, "文本.zip"))) throw new Exception("复制后未清理服务端临时 ZIP");
        Console.WriteLine("通过：右键复制文件夹，剪贴板可在资源管理器粘贴且清理服务端临时 ZIP");
        await browser.AddArchiveAsync((RemoteEntry)folder.Tag);
        await WaitAsync(() => !browser.IsBusy && File.Exists(Path.Combine(root, "文本.zip")) && grid.Items.Cast<RemoteEntry>().Any(e => e.IsZip));
        if (((ProgressBar)browser.FindName("UploadProgress")).Value != 100) throw new Exception("压缩完成后客户端进度不是 100%");
        Console.WriteLine("通过：服务端压缩 ZIP 并刷新列表和进度");
        var zip = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "文本.zip");
        var directory = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "文本");
        grid.SelectedItem = zip; grid.UpdateLayout();
        // 非日期层/非对线文件夹不允许标注
        grid.SelectedItem = directory; grid.UpdateLayout();
        if (((Button)browser.FindName("AnnotateButton")).IsEnabled) throw new Exception("非对线文件夹不应允许标注");
        grid.SelectedItem = zip; grid.UpdateLayout();
        var row = (DataGridRow?)grid.ItemContainerGenerator.ContainerFromItem(directory)
            ?? throw new Exception("未找到用于右键点击的目录行");
        grid.SelectedItems.Add(grid.Items.Cast<RemoteEntry>().First(item => item != zip && item != directory));
        var selectedRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(zip);
        selectedRow.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
        if (grid.SelectedItems.Count != 2 || !grid.SelectedItems.Contains(zip))
            throw new Exception("多选列表右键已选中的行应保留当前选择");
        string before = $"before={(grid.SelectedItem as RemoteEntry)?.Name ?? "(null)"}/rowSelected={row.IsSelected}";
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
        // 实际打开行菜单，确认菜单项对应被右键的文件夹而非原选中的 ZIP。
        if (!ReferenceEquals(grid.SelectedItem, directory) || grid.SelectedItems.Count != 1)
            throw new Exception($"列表右键未选中对应行；{before} after={(grid.SelectedItem as RemoteEntry)?.Name ?? "(null)"} rowSelectedNow={row.IsSelected} count={grid.SelectedItems.Count}");
        // 触发框架的 ContextMenuOpening 路由事件，使用用户点击时的处理器。
        OpenContext(row);
        var directoryMenu = row.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray();
        if (!directoryMenu.SequenceEqual(new[] { "复制" })) throw new Exception("普通文件夹右键应只显示复制");
        var copyButton = row.ContextMenu.Items.OfType<MenuItem>().First();
        if (copyButton.Icon is not System.Windows.Shapes.Path || copyButton.InputGestureText != "Ctrl+C")
            throw new Exception("文件列表的复制菜单应显示图标和快捷键");
        var zipNode = ((TreeViewItem)tree.Items[0]).Items.Cast<TreeViewItem>().Single(n => ((RemoteEntry)n.Tag).Name == "文本.zip");
        OpenContext(zipNode);
        if (zipNode.ContextMenu.Items.Count != 3 || ((MenuItem)zipNode.ContextMenu.Items[0]).Header?.ToString() != "复制" || ((MenuItem)zipNode.ContextMenu.Items[2]).Header?.ToString() != "删除服务端文件…") throw new Exception("ZIP 复制或删除菜单错误");
        string output = Path.Combine(temp, "ui-zip-download.zip");
        await browser.DownloadEntryAsync(zip, output);
        if (!File.Exists(output) || ((ProgressBar)browser.FindName("UploadProgress")).Value != 100) throw new Exception("界面 ZIP 下载未完成");
        await WaitAsync(() => ((DataGrid)server.FindName("TransferGrid")).Items.Cast<RemoteTransferProgress>().Any(p => p.Stage == "下载完成"));
        Console.WriteLine("通过：列表右键选中正确文件，ZIP 下载校验成功，服务端进度列表收到完成状态");
        string folderOutput = Path.Combine(temp, "ui-folder-download.zip");
        await browser.DownloadEntryAsync(directory, folderOutput);
        if (!File.Exists(folderOutput) || !File.Exists(Path.Combine(root, "文本 (1).zip"))) throw new Exception("文件夹打包下载失败");
        var localBrowser = (RemoteServer::RemoteFiles.Desktop.RemoteBrowser)server.FindName("Browser");
        string localOutput = Path.Combine(temp, "server-folder-download.zip");
        await localBrowser.DownloadEntryAsync(directory, localOutput);
        if (!File.Exists(localOutput)) throw new Exception("服务端本地浏览器文件夹打包下载失败");
        Console.WriteLine("通过：客户端和服务端浏览器均可指定文件夹打包下载");
        var ignored = ((TreeViewItem)tree.Items[0]).Items.Cast<TreeViewItem>().Single(n => ((RemoteEntry)n.Tag).Name == "ignored.dat");
        await browser.AddArchiveAsync((RemoteEntry)ignored.Tag);
        await WaitAsync(() => !browser.IsBusy && grid.Items.Cast<RemoteEntry>().Any(e => e.Name == "ignored.dat.zip"));
        var extra = grid.Items.Cast<RemoteEntry>().Single(e => e.Name == "ignored.dat.zip");
        await browser.DeleteEntryAsync(extra);
        if (File.Exists(Path.Combine(root, extra.Path)) || grid.Items.Cast<RemoteEntry>().Any(e => e.Path == extra.Path) || !File.Exists(Path.Combine(root, "ignored.dat"))) throw new Exception("界面删除 ZIP 或刷新失败");
        Console.WriteLine("通过：普通文件生成 ZIP，删除多余 ZIP 后刷新列表且保留源文件");
    }
}
