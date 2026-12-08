extern alias RemoteServer;
extern alias RemoteClient;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Transfer.Core.Remote;
using ClientBrowser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using ServerWindow = RemoteServer::RemoteFiles.Server.MainWindow;
using ImageViewer = RemoteClient::RemoteFiles.Desktop.ImageViewer;
using AnnotationPanel = RemoteClient::RemoteFiles.Desktop.AnnotationPanel;

internal static partial class RemoteWindowChecks
{
    private static object NgPart(ClientBrowser browser, string name) =>
        ((FrameworkElement)browser.FindName("NgOverviewPanel")).FindName(name)
        ?? throw new Exception("NG 组件缺少控件：" + name);

    private static void OpenContext(FrameworkElement row)
    {
        // ContextMenuEventArgs 构造器非公开，使用框架事件参数触发相同的路由处理。
        var args = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, new object[] { row, true, 0d, 0d }, null)!;
        row.RaiseEvent(args);
    }
    private static void CheckLegacyClientSettingsMigration(string temp)
    {
        string source = Path.Combine(temp, "legacy-client-settings");
        string target = Path.Combine(temp, "migrated-client-settings");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        var migrate = typeof(RemoteClient::RemoteFiles.Client.App).GetMethod("MigrateLegacySettings",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        void RunMigration() => migrate.Invoke(null, [source, target]);

        foreach (string name in new[] { "remote-client.json", "theme.json", "layout-remote-client.json", "operator.json", "ngfilter.json" })
            File.WriteAllText(Path.Combine(source, name), name);
        string localTheme = Path.Combine(target, "theme.json");
        File.WriteAllText(localTheme, "部署目录已有主题");
        string legacyOperator = Path.Combine(source, "operator.json");
        string localOperator = Path.Combine(target, "operator.json");
        using (File.Open(legacyOperator, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            RunMigration();
            if (File.Exists(localOperator)) throw new Exception("旧操作人配置被锁定时应留待下次启动重试");
        }
        RunMigration();
        foreach (string name in new[] { "remote-client.json", "layout-remote-client.json", "operator.json" })
            if (File.ReadAllText(Path.Combine(target, name)) != name) throw new Exception("客户端旧配置未迁移：" + name);
        if (File.ReadAllText(localTheme) != "部署目录已有主题" || File.Exists(Path.Combine(target, "ngfilter.json")))
            throw new Exception("迁移应保留已有客户端配置并限制迁移范围");
        File.Delete(localOperator);
        RunMigration();
        if (File.Exists(localOperator) || File.ReadAllText(legacyOperator) != "operator.json"
            || Directory.EnumerateFiles(target, "*.tmp").Any())
            throw new Exception("迁移应只成功执行一次，保留旧配置并清理临时文件");
        Console.WriteLine("通过：旧客户端配置迁移、已有设置保留、失败重试和重复启动");
    }

    private static async Task CheckViewerMinimizeAsync(ImageViewer viewer)
    {
        var owner = viewer.Owner ?? throw new Exception("查看器应从文件列表打开");
        var path = viewer.CurrentPath;
        var minimize = FindButton(viewer, "最小化") ?? throw new Exception("查看器缺少最小化按钮");
        minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => viewer.WindowState == WindowState.Minimized);

        var handle = new System.Windows.Interop.WindowInteropHelper(viewer).Handle;
        if (!GetWindowRect(handle, out var bounds)) throw new Exception("无法读取最小化窗口的位置");
        if (!viewer.ShowInTaskbar || MonitorFromRect(ref bounds, 0) != IntPtr.Zero)
            throw new Exception($"查看器最小化后应从任务栏恢复，桌面不能留有横条（窗口坐标 {bounds.Left}, {bounds.Top}）");

        viewer.Activate();
        ShowWindow(handle, 9); // SW_RESTORE：模拟任务栏恢复
        await WaitAsync(() => viewer.WindowState == WindowState.Normal);
        if (!viewer.IsVisible || viewer.Owner != owner || viewer.CurrentPath != path)
            throw new Exception("从最小化恢复后应保留所属窗口和当前图片");
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WindowBounds { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out WindowBounds bounds);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref WindowBounds bounds, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private static void CheckFileDragGesture(ClientBrowser browser, DataGrid grid)
    {
        var originalKeys = new byte[256];
        if (!GetKeyboardState(originalKeys)) throw new Exception("无法读取测试线程键盘状态");
        var plainKeys = (byte[])originalKeys.Clone();
        foreach (int key in new[] { 0x11, 0xA2, 0xA3 }) plainKeys[key] = 0;
        var controlKeys = (byte[])plainKeys.Clone();
        controlKeys[0x11] = controlKeys[0xA2] = 0x80;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var armed = typeof(ClientBrowser).GetField("dragArmed", flags)!;
        var selection = typeof(ClientBrowser).GetField("dragSelection", flags)!;
        void Press(UIElement target) => grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = target });
        Clipboard.SetText("拖动检查：仅选择");
        try
        {
            if (!SetKeyboardState(plainKeys)) throw new Exception("无法设置测试线程键盘状态");
            grid.SelectedItem = grid.Items[0];
            grid.UpdateLayout();
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
            Press(row);
            if ((bool)armed.GetValue(browser)!) throw new Exception("普通点击和移动不应启动文件拖出");
            grid.SelectedItems.Add(grid.Items[1]);
            if (!SetKeyboardState(controlKeys) || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                throw new Exception("测试线程未能模拟 Ctrl");
            Press(row);
            if (!(bool)armed.GetValue(browser)! || selection.GetValue(browser) is not RemoteEntry[] { Length: 2 })
                throw new Exception($"Ctrl 拖动已选中行时应保留原有多选内容；armed={armed.GetValue(browser)}，selected={grid.SelectedItems.Count}，row={row.IsSelected}，snapshot={(selection.GetValue(browser) as RemoteEntry[])?.Length}");
            SetKeyboardState(plainKeys);
            grid.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.PreviewMouseMoveEvent });
            if ((bool)armed.GetValue(browser)! || selection.GetValue(browser) is not null)
                throw new Exception("移动前松开 Ctrl 应取消拖出");
            SetKeyboardState(controlKeys);
            Press(FindHeader(grid, "名称")!);
            if ((bool)armed.GetValue(browser)!) throw new Exception("Ctrl 拖动列头不应复制文件");
            Press(grid);
            if ((bool)armed.GetValue(browser)!) throw new Exception("Ctrl 拖动列表空白处不应复制已有选中项");
            if (Clipboard.GetText() != "拖动检查：仅选择" || browser.IsBusy)
                throw new Exception("选择和取消拖动时不应启动复制或改写剪贴板");
        }
        finally
        {
            SetKeyboardState(originalKeys);
            grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            grid.SelectedItems.Clear();
            Clipboard.Clear();
        }
        Console.WriteLine("通过：拖出要求 Ctrl，保留多选，松开 Ctrl 取消，普通选择和拖列头不触发复制");
    }

    private static async Task CheckDragPreviewAsync(Window owner, RemoteFileClient endpoint, DataGrid grid, string temp)
    {
        var type = typeof(ClientBrowser).Assembly.GetType("RemoteFiles.Desktop.RemoteDragPreview")!;
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var entries = grid.Items.Cast<RemoteEntry>().ToArray();
        var image = entries.First(entry => entry.IsImage);
        var folder = entries.First(entry => entry.IsDirectory);
        var library = new RemoteEntry("sample.dll", "sample.dll", false, 0, default, default);
        foreach (var selection in new[] { new[] { image }, new[] { folder }, new[] { library }, new[] { image, folder } })
        {
            var preview = (Window)Activator.CreateInstance(type, flags, null, [endpoint, selection, owner, true], null)!;
            try
            {
                preview.Show();
                preview.Left = preview.Top = -32000;
                await (Task)type.GetProperty("ThumbnailReady", flags)!.GetValue(preview)!;
                await FlushAsync(preview);
                if (preview.IsActive || preview.IsHitTestVisible || preview.ShowInTaskbar)
                    throw new Exception("拖动预览应保持不激活、不拦截鼠标且不显示任务栏按钮");
                var source = FindImage(preview)?.Source as BitmapSource;
                if (source is null || !source.IsFrozen
                    || selection[0].IsImage && source is not BitmapImage
                    || !selection[0].IsImage && source.PixelWidth < 32)
                    throw new Exception("图片应读取真实缩略图，文件夹和其他类型应显示大图标");
                if (selection.Length > 1 && !FindTextBlocks(preview).Any(text => text.Text == "2"))
                    throw new Exception("多选拖动应显示项目数量");
                var content = (FrameworkElement)preview.Content;
                var snapshot = new RenderTargetBitmap(192, 240, 144, 144, PixelFormats.Pbgra32);
                snapshot.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(snapshot));
                using (var output = File.Create(Path.Combine(temp, $"drag-preview-{selection[0].Name}-{selection.Length}.png")))
                    encoder.Save(output);
                var released = (Task<bool>)type.GetMethod("WaitForReleaseAsync", flags)!.Invoke(preview, null)!;
                preview.Close();
                if (await released) throw new Exception("关闭预览应取消复制");
            }
            finally { ((IDisposable)preview).Dispose(); }
        }
        var sourceType = typeof(ClientBrowser).Assembly.GetType("RemoteFiles.Desktop.RemoteFileDataObject+DropSource")!;
        var dropSource = Activator.CreateInstance(sourceType, flags, null, new object?[] { null }, null)!;
        var continueDrag = sourceType.GetMethod("QueryContinueDrag")!;
        if ((int)continueDrag.Invoke(dropSource, [false, 9])! != 0
            || (int)continueDrag.Invoke(dropSource, [false, 8])! != 0x40100
            || (int)continueDrag.Invoke(dropSource, [false, 1])! != 0x40101
            || (int)continueDrag.Invoke(dropSource, [true, 9])! != 0x40101)
            throw new Exception("拖动应在松开鼠标时放下，在松开 Ctrl 或按 Esc 时取消");
        Console.WriteLine("通过：拖动图片缩略图、文件夹和文件大图标、多选数量、无焦点抢占及取消清理");
    }

    private static void CheckInlineAnnotationPath(ImageViewer window, string folderPath)
    {
        window.UpdateLayout();
        var path = FindTextBlocks(window).Single(block => block.Text == folderPath);
        var title = FindTextBlocks(window).Single(block => block.TextAlignment == TextAlignment.Center
            && Equals(block.ToolTip, window.CurrentPath));
        var pathCenter = path.TranslatePoint(new Point(0, path.ActualHeight / 2), window);
        var titleCenter = title.TranslatePoint(new Point(title.ActualWidth / 2, title.ActualHeight / 2), window);
        if (Math.Abs(pathCenter.Y - titleCenter.Y) > 1 || Math.Abs(titleCenter.X - window.ActualWidth / 2) > 1
            || pathCenter.X + path.ActualWidth >= titleCenter.X - title.ActualWidth / 2)
            throw new Exception("短路径应填入标题栏左侧，图片名保持居中且不重叠");
    }

    private static void CheckAnnotationTitle(ImageViewer window, string name, string folderPath)
    {
        window.UpdateLayout();
        var title = FindTextBlocks(window).SingleOrDefault(block => block.TextAlignment == TextAlignment.Center
            && block.Text == name && Equals(block.ToolTip, window.CurrentPath))
            ?? throw new Exception("标注窗口标题栏应显示当前图片名");
        var path = FindTextBlocks(window).Single(block => block.Text == folderPath);
        double titleCenter = title.TranslatePoint(new Point(title.ActualWidth / 2, 0), window).X;
        if (Math.Abs(titleCenter - window.ActualWidth / 2) > 1) throw new Exception("图片名应保持居中");
        var pathTop = path.TranslatePoint(new Point(0, 0), window).Y;
        var titleBottom = title.TranslatePoint(new Point(0, title.ActualHeight), window).Y;
        var listTop = FindTextBlocks(window).Single(block => block.Text == "图片列表").TranslatePoint(new Point(0, 0), window).Y;
        if (path.TextTrimming != TextTrimming.CharacterEllipsis || path.TextWrapping != TextWrapping.NoWrap
            || pathTop + path.ActualHeight > listTop
            || Math.Abs(pathTop + path.ActualHeight / 2 - (titleBottom - title.ActualHeight / 2)) > 1)
            throw new Exception("长路径应在标题栏左侧单行省略，与居中的文件名垂直对齐");
    }
    private static void CheckImageName(ImageViewer window, string name)
    {
        var blocks = FindTextBlocks(window).ToArray();
        // 名称只应出现在标题栏一处，底部状态栏显示格式、尺寸和大小。
        int occurrences = blocks.Count(b => b.Text.Contains(name));
        if (occurrences != 1) throw new Exception($"图片名称应只出现一次，实际 {occurrences} 次：{name}");
        var title = blocks.FirstOrDefault(b => b.Text == name && b.FontWeight.ToOpenTypeWeight() >= 600)
            ?? throw new Exception("标题栏未加粗显示图片名称：" + name);
        if (title.ToolTip?.ToString()?.EndsWith(name) != true) throw new Exception("标题未显示完整路径");
        if (!blocks.Any(b => b.Text.Contains("PNG")) || !blocks.Any(b => b.Text.Contains("×")))
            throw new Exception("底部未显示图片格式和尺寸");
    }
    private static IEnumerable<TextBlock> FindTextBlocks(DependencyObject parent)
    {
        if (parent is TextBlock block) yield return block;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in FindTextBlocks(VisualTreeHelper.GetChild(parent, i))) yield return child;
    }
    private static void CheckNamePresentation(DataGrid grid)
    {
        string[] names = ["10", "2", "1", "A6-DPQG-020", "A6-DPQG-009"];
        grid.Columns[0].SortDirection = null;
        grid.ItemsSource = names.Select(n => new RemoteEntry(n, n, true, 0, default, default)).ToArray();
        grid.UpdateLayout();
        var header = FindHeader(grid, "名称") ?? throw new Exception("找不到名称列标题");
        var click = typeof(System.Windows.Controls.Primitives.DataGridColumnHeader).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        click.Invoke(header, null);
        header.UpdateLayout();
        var nameArrow = header.Template.FindName("SortArrow", header) as System.Windows.Shapes.Path;
        if (nameArrow?.Visibility != Visibility.Visible) throw new Exception("名称升序未显示排序箭头");
        if (!grid.Items.Cast<RemoteEntry>().Select(e => e.Name).SequenceEqual(new[] { "1", "2", "10", "A6-DPQG-009", "A6-DPQG-020" }))
            throw new Exception("名称升序未按数字大小排序");
        click.Invoke(header, null);
        header.UpdateLayout();
        if (nameArrow?.Visibility != Visibility.Visible) throw new Exception("名称降序未显示排序箭头");
        if (!grid.Items.Cast<RemoteEntry>().Select(e => e.Name).SequenceEqual(new[] { "A6-DPQG-020", "A6-DPQG-009", "10", "2", "1" }))
            throw new Exception("名称降序未按数字大小排序");
        grid.UpdateLayout();
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
        if (FindImage(row)?.Source == null) throw new Exception("名称列缺少文件夹图标");
        var icons = new RemoteClient::RemoteFiles.Desktop.FileIconConverter();
        foreach (string name in new[] { "图片.jpg", "图片.png", "文件.txt", "应用.exe", "压缩.zip", "未知.unknown123", "无扩展名" })
            if (icons.Convert(new RemoteEntry(name, name, false, 0, default, default), typeof(ImageSource), null!, System.Globalization.CultureInfo.InvariantCulture) is not ImageSource)
                throw new Exception("缺少文件类型图标：" + name);
        var typeHeader = FindHeader(grid, "类型") ?? throw new Exception("找不到类型列标题");
        click.Invoke(typeHeader, null);
        if (grid.Columns[1].SortDirection == null) throw new Exception("切换其他列后无法排序");
        typeHeader.UpdateLayout();
        header.UpdateLayout();
        var typeArrow = typeHeader.Template.FindName("SortArrow", typeHeader) as System.Windows.Shapes.Path;
        if (typeArrow?.Visibility != Visibility.Visible || nameArrow?.Visibility != Visibility.Collapsed)
            throw new Exception("切换排序列后箭头状态错误");
        Console.WriteLine("通过：名称自然排序、其他列排序及常见文件类型图标");
    }
    private static System.Windows.Controls.Primitives.DataGridColumnHeader? FindHeader(DependencyObject parent, string label)
    {
        if (parent is System.Windows.Controls.Primitives.DataGridColumnHeader header && Equals(header.Content, label)) return header;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindHeader(VisualTreeHelper.GetChild(parent, i), label) is { } child) return child;
        return null;
    }
    private static async Task CheckImageContextMenuAsync(ImageViewer viewer, string original)
    {
        var stage = (Grid)typeof(ImageViewer).GetField("stage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(viewer)!;
        var menu = stage.ContextMenu ?? throw new Exception("图片区域缺少右键菜单");
        menu.PlacementTarget = stage;
        menu.IsOpen = true;
        await FlushAsync(menu);
        var copy = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "复制"));
        if (menu.Items.Count != 1) throw new Exception("图片右键菜单暂时只应显示复制");
        if (!copy.IsEnabled || copy.InputGestureText != "Ctrl+C" || copy.Icon is null)
            throw new Exception("图片复制菜单状态错误");
        if (!Equals(menu.FindResource("SurfaceBrush"), viewer.FindResource("SurfaceBrush")))
            throw new Exception("图片右键菜单未沿用查看器配色");
        if (Environment.GetEnvironmentVariable("FILETRANSFER_IMAGE_MENU_PREVIEW") is { Length: > 0 } preview)
        {
            var rendered = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            rendered.Render(menu);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rendered));
            using var stream = File.Create(preview);
            encoder.Save(stream);
        }
        menu.IsOpen = false;
        Clipboard.Clear();
        copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        BitmapSource? bitmap = null;
        // OLE 可能已公布图片格式但尚未完成渲染；等待可读取的图片，而不仅是格式存在。
        await WaitAsync(() => (bitmap = Clipboard.GetImage()) is not null && Clipboard.ContainsFileDropList());
        string cached = Clipboard.GetFileDropList().Cast<string>().Single();
        if (!File.ReadAllBytes(cached).SequenceEqual(File.ReadAllBytes(original)))
            throw new Exception("图片复制未保留原始文件内容");
        if (bitmap is null || bitmap.PixelWidth != 2 || bitmap.PixelHeight != 2)
            throw new Exception($"复制缺少原图剪贴板数据：{bitmap?.PixelWidth}×{bitmap?.PixelHeight}");
        Console.WriteLine("通过：图片菜单仅保留复制、配色正确、复制原文件及图片双格式");
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindDescendant<T>(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }
    private static Image? FindImage(DependencyObject parent)    {
        if (parent is Image image) return image;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindImage(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }
    private static Button? FindButton(DependencyObject parent, string tooltip)
    {
        // 图片切换箭头改为悬停显示后不再挂 ToolTip，名字改由 AutomationProperties 提供。
        if (parent is Button button && (Equals(button.ToolTip, tooltip) || System.Windows.Automation.AutomationProperties.GetName(button) == tooltip)) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindButton(VisualTreeHelper.GetChild(parent, i), tooltip) is { } child) return child;
        return null;
    }
    private static TextBlock? FindTextBlock(DependencyObject parent, string text)
    {
        if (parent is TextBlock block && block.Text == text) return block;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindTextBlock(VisualTreeHelper.GetChild(parent, i), text) is { } child) return child;
        return null;
    }
    private static Button? FindButtonByContent(DependencyObject parent, string content)
    {
        if (parent is Button button && Equals(button.Content, content)) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindButtonByContent(VisualTreeHelper.GetChild(parent, i), content) is { } child) return child;
        return null;
    }
    private static void Prepare(Window window) { window.ShowActivated = false; window.ShowInTaskbar = false; window.Left = -32000; window.Top = -32000; }
    private static void Click(FrameworkElement window, string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { while (!condition()) await Task.Delay(30, timeout.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            string windows = string.Join(" | ", Application.Current.Windows.Cast<Window>().Select(window =>
                $"{window.GetType().Name}: {window.Title}; Visible={window.IsVisible}; Active={window.IsActive}; Focus={FocusManager.GetFocusedElement(window)}"));
            throw new TimeoutException("窗口检查等待超时；" + windows);
        }
    }
    private static async Task FlushAsync(System.Windows.Threading.DispatcherObject target)
    {
        await target.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
    private static RemoteEntry? SelectedTreeEntry(TreeView tree)
    {
        static RemoteEntry? Walk(ItemCollection items)
        {
            foreach (var item in items.OfType<TreeViewItem>())
            {
                if (item.IsSelected) return item.Tag as RemoteEntry;
                if (Walk(item.Items) is { } nested) return nested;
            }
            return null;
        }
        return Walk(tree.Items);
    }
    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer scroll) return scroll;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }
    private static async Task CloseAsync(Window window)
    {
        var closed = new TaskCompletionSource(); window.Closed += (_, _) => closed.TrySetResult();
        window.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
