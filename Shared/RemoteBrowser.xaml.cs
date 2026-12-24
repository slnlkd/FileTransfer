using System.IO;
using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;
public partial class RemoteBrowser : UserControl
{
    private RemoteFileClient? client;
    private int connectionVersion;
    private CancellationToken connectionToken;
    private readonly DirectoryNavigationState navigation = new();
    private string directory => navigation.Path;
    private string? fullDirectoryPath;
    private readonly BrowserOperationState operations = new();
    private bool busy => operations.IsBusy;
    private readonly ViewerCoordinator viewers = new();
    private BrowserAnnotationWorkflow? annotationWorkflow;
    private DayAnnotationSession? dayAnnotationSession;
    private ImageViewer? annotationWindow => viewers.AnnotationWindow;
    private bool rebuilding;
    private bool suppressTreeSelected;
    private UIElement? sharedFooter;
    // 逐级展开并选中时，Expanded 处理器不能再拉一次子项，否则会把刚选中的节点替换掉。
    private bool syncingTree;
    private System.Collections.ObjectModel.ObservableCollection<RemoteEntry> entries => navigation.Entries;
    private int totalCount => navigation.Total;
    private bool allLoaded => navigation.AllLoaded;
    private Task pageLoad => navigation.PageLoad;
    private readonly HashSet<TreeViewItem> loadingTreeNodes = [];
    private int navigationVersion => navigation.ListingVersion;
    private static readonly TimeSpan BusyIndicatorDelay = TimeSpan.FromMilliseconds(150);
    private const int LargeTextThreshold = 1024 * 1024;
    private readonly DispatcherTimer busyIndicatorTimer = new(DispatcherPriority.Normal) { Interval = BusyIndicatorDelay };
    private Window? hostWindow;
    private int pendingUp;
    private bool navigatingUp;
    private string? listFilter;
    private NgProgressViewModel ngProgress => NgOverviewPanel.Model;
    private string? ngOverviewPath => ngProgress.Path;
    private bool ngOverviewHasResult => ngProgress.HasResult;
    private Func<string, string?>? localEmptyText = null;
    private ScrollViewer? fileScroll;
    private bool scrollHooked;
    private bool scrollResetPending;
    private Point dragOrigin;
    private bool dragArmed;
    private RemoteEntry[]? dragSelection;
    private bool dragInProgress;
    public event Action<string, string, Range?>? StatusChanged;
    public event Action<string, double, bool, bool>? ProgressChanged;
    public event Action<int, int?>? SelectionCountChanged;
    public bool IsBusy => busy || dragInProgress;
    internal string CurrentDirectory => directory;
    public string? ProtocolWarning { get; private set; }
    public static readonly DependencyProperty PageTitleProperty =
        DependencyProperty.Register(nameof(PageTitle), typeof(string), typeof(RemoteBrowser), new PropertyMetadata("文件浏览"));
    public string PageTitle { get => (string)GetValue(PageTitleProperty); private set => SetValue(PageTitleProperty, value); }
    private GridLength sidebarWidth = new(222);

    internal NgOverviewView Overview => NgOverviewPanel;

    internal void EnableFilesLayout()
    {
        if (FilesNavigation.Visibility == Visibility.Visible) return;
        NgOverviewPanel.EnableFilesPreview((batch, session) =>
        {
            if (session != connectionVersion || client is not { } endpoint) return null;
            Func<CancellationToken, Task<RemoteAnnotation?>>? findAnnotation = null;
            if (batch.Annotated)
            {
                findAnnotation = async ct =>
                {
                    var history = await endpoint.GetAnnotationHistoryAsync(batch.Path, ct);
                    return history.Where(item => !string.IsNullOrEmpty(item.ImageName))
                        .OrderByDescending(item => item.UpdatedAt ?? DateTime.MinValue)
                        .FirstOrDefault()
                        ?? history.OrderByDescending(item => item.UpdatedAt ?? DateTime.MinValue).FirstOrDefault();
                };
            }
            return new NgBatchPreview(batch.Path, session, endpoint.ReadImageAsync, findAnnotation);
        }, async (path, ct) =>
        {
            var endpoint = Endpoint;
            return (await endpoint.CallAsync(new("list", path), ct)).Entries ?? [];
        });
        NgOverviewPanel.LayoutChanged += (_, _) => UpdateFilesChromePlacement();
        NgOverviewPanel.IsVisibleChanged += (_, _) => UpdateFilesChromePlacement();
        // 复用含现场筛选器的原控件，服务端仍使用原来的单行工具栏。
        FilesNavigation.Visibility = Visibility.Visible;
        if (ngFilterToggle is null) NgShortcut.Visibility = Visibility.Collapsed;
        NavigationGrid.Children.Remove(FilterHost);
        NavigationGrid.Children.Remove(AnnotationCommands);
        FileCommands.Children.Insert(0, FilterHost);
        // Files 从侧栏进入标注，普通文件列表不挂载旧版筛选及进度控件。
        CommandBar.Visibility = Visibility.Visible;
        NavigationSurface.SetResourceReference(BackgroundProperty, "CanvasBrush");
        NavigationSurface.BorderThickness = new Thickness(0);
        NavigationSurface.Padding = new Thickness(5, 7, 2, 7);
        HistoryBack.Visibility = HistoryForward.Visibility = Visibility.Visible;
        UpButton.Width = RefreshButton.Width = 40;
        PathBar.MinHeight = 34;
        PathBar.CornerRadius = new CornerRadius(17);
        PathIcon.Visibility = Visibility.Collapsed;
        FilesPathIcon.Visibility = Visibility.Visible;
        Workspace.Background = Brushes.Transparent;
        Workspace.Margin = new Thickness(10, 0, 10, 9);
        SidebarColumn.MinWidth = 192;
        SidebarColumn.MaxWidth = 300;
        SidebarColumn.Width = sidebarWidth;
        Workspace.ColumnDefinitions[1].Width = new GridLength(6);
        SidebarSplitter.Width = 6;
        SidebarSplitter.Background = Brushes.Transparent;
        SidebarSplitter.Foreground = Brushes.Transparent;
        SplitterLine.Visibility = Visibility.Collapsed;
        SidebarPane.SetResourceReference(Border.BackgroundProperty, "PaneBrush");
        ListingPane.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        SidebarPane.Padding = new Thickness(4);
        ListingPane.Padding = new Thickness(4, 0, 4, 0);
        foreach (var pane in new[] { SidebarPane, ListingPane })
        {
            pane.CornerRadius = new CornerRadius(8);
            pane.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            pane.BorderThickness = new Thickness(1);
        }
        DirectoryHeading.Visibility = Visibility.Collapsed;
        CopyPathButton.Width = CopyPathButton.Height = 32;
        FolderTree.Padding = new Thickness(0, 4, 0, 0);
        FolderTree.ItemsPanel = (ItemsPanelTemplate)FindResource("FilesTreePanel");
        FolderTree.Template = (ControlTemplate)FindResource("FilesTree");
        UpdateFileCommands();
        UpdateFilesChromePlacement();
    }

    public void ToggleSidebar()
    {
        bool hide = SidebarPane.Visibility == Visibility.Visible;
        if (hide) sidebarWidth = SidebarColumn.Width;
        SidebarPane.Visibility = SidebarSplitter.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        UpdateNgShortcut();
        UpdateFilesChromePlacement();
        SidebarColumn.MinWidth = hide ? 0 : 192;
        SidebarColumn.Width = hide ? new GridLength(0) : sidebarWidth;
        Workspace.ColumnDefinitions[1].Width = new GridLength(hide ? 0 : 6);
    }

    internal void SetSidebarVisible(bool visible)
    {
        if ((SidebarPane.Visibility == Visibility.Visible) != visible) ToggleSidebar();
    }

    internal void AttachSharedChrome(UIElement actions, UIElement footer)
    {
        ActionsSlot.Child = actions;
        sharedFooter = footer;
        UpdateFilesChromePlacement();
    }

    private void PlaceSharedFooter()
    {
        if (sharedFooter is not { } footer) return;
        if (ReferenceEquals(FooterSlot.Child, footer)) FooterSlot.Child = null;
        if (NgOverviewPanel.HasSharedFooter(footer)) NgOverviewPanel.SetSharedFooter(null);
        if (FilesNavigation.Visibility == Visibility.Visible && NgOverviewPanel.Visibility == Visibility.Visible && NgOverviewPanel.IsDetails)
            NgOverviewPanel.SetSharedFooter(footer);
        else
            FooterSlot.Child = footer;
    }

    private void UpdateFilesChromePlacement()
    {
        if (FilesNavigation.Visibility != Visibility.Visible) return;
        bool overview = NgOverviewPanel.Visibility == Visibility.Visible;
        bool details = overview && NgOverviewPanel.IsDetails;
        FileCommands.Visibility = overview ? Visibility.Collapsed : Visibility.Visible;
        CommandBar.Visibility = overview && SidebarPane.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (details)
        {
            ListingPane.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
            ListingPane.BorderThickness = new Thickness(0);
            ListingPane.Padding = new Thickness(0);
            ListingPane.CornerRadius = new CornerRadius(0);
        }
        else
        {
            ListingPane.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            ListingPane.BorderThickness = new Thickness(1);
            ListingPane.Padding = new Thickness(4, 0, 4, 0);
            ListingPane.CornerRadius = new CornerRadius(8);
        }
        PlaceSharedFooter();
    }

    internal void DockSidebarActions(UIElement? reports, UIElement? settings)
    {
        SidebarSlot.Child = reports;
        SettingsSlot.Child = settings;
    }

    internal void DetachSharedChrome()
    {
        DockSidebarActions(null, null);
        ActionsSlot.Child = null;
        if (sharedFooter is not null)
        {
            if (NgOverviewPanel.HasSharedFooter(sharedFooter)) NgOverviewPanel.SetSharedFooter(null);
            if (ReferenceEquals(FooterSlot.Child, sharedFooter)) FooterSlot.Child = null;
        }
        sharedFooter = null;
        FooterSlot.Child = null;
    }

    internal bool IsForegroundPage { get; set; } = true;

    internal bool HasActiveOperation => operations.IsBusy;
    internal void CancelActiveOperation() => operations.Cancel();
    internal bool HasAnnotationWindow => viewers.AnnotationWindow is not null;
    internal IReadOnlyList<Window> ViewerWindows => viewers.Windows;

    internal async Task WaitForAnnotationWritesAsync()
    {
        while (viewers.AnnotationWindow is { IsAnnotationWriting: true } window && window.IsVisible)
            await Task.Delay(20);
    }

    internal bool CloseAnnotationWindow()
    {
        if (viewers.AnnotationWindow is not { } window) return true;
        window.Close();
        return !window.IsVisible;
    }

    internal bool CloseSecondaryViewers()
    {
        foreach (var window in viewers.Windows.Where(item => !ReferenceEquals(item, viewers.AnnotationWindow)).ToArray())
        {
            window.Close();
            if (window.IsVisible) return false;
        }
        return true;
    }

    internal void ClosePage()
    {
        Disconnect();
        viewers.AnnotationWindow?.Close();
        foreach (var window in viewers.Windows.ToArray()) window.Close();
    }

    private void UpdateFileCommands()
    {
        if (FilesNavigation.Visibility != Visibility.Visible) return;
        bool listing = FileGrid.Visibility == Visibility.Visible;
        BrowseShortcut.IsEnabled = NgShortcut.IsEnabled = client is not null && !IsBusy;
        NgShortcut.ToolTip = IsEquipmentRoot(directory) ? "查看当前机台的 NG 批次" : "自动定位机台并查看 NG 批次";
        System.Windows.Controls.Primitives.Selector.SetIsSelected(NgShortcut, !listing);
        PageTitle = !listing ? "开始标注" : directory.Length == 0 ? "文件浏览" : directory.Split('/').Last();
        HistoryBack.IsEnabled = navigation.BackPath != null;
        HistoryForward.IsEnabled = navigation.ForwardPath != null;
        UpButton.IsEnabled = directory.Length > 0;
        RefreshButton.IsEnabled = UploadButton.IsEnabled = client != null;
        ColumnButton.IsEnabled = listing && !IsBusy;
        CopySelection.IsEnabled = listing && !IsBusy && FileGrid.SelectedItems.Count > 0;
        DownloadButton.IsEnabled = CopySelection.IsEnabled && FileGrid.SelectedItems.Count == 1 &&
            FileGrid.SelectedItem is RemoteEntry { IsDirectory: true } or RemoteEntry { IsZip: true };
    }

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        bool back = sender == HistoryBack;
        if ((back ? navigation.BackPath : navigation.ForwardPath) is not { } path) return;
        await ExecuteAsync(ct => NavigateCoreAsync(path, path.Length == 0, ct, false, back ? -1 : 1), cancellable: true);
    }

    private void Columns_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ColumnButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        ColumnSettings_Opened(menu, e);
        menu.IsOpen = true;
    }

    private async void CopySelection_Click(object sender, RoutedEventArgs e) =>
        await CopyToClipboardAsync(FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray());

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (FileGrid.SelectedItem is not RemoteEntry entry || client == null || IsBusy) return;
        var endpoint = client;
        var dialog = new SaveFileDialog
        {
            Title = "下载到本地（请选择新文件名）", Filter = "ZIP 压缩包|*.zip",
            FileName = Path.GetFileName(entry.Name) + (entry.IsDirectory ? ".zip" : ""),
            DefaultExt = ".zip", OverwritePrompt = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && ReferenceEquals(client, endpoint))
            await DownloadEntryAsync(entry, dialog.FileName);
    }
    private async void Grid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        if (CollectionViewSource.GetDefaultView(FileGrid.ItemsSource) is not ListCollectionView view) return;
        int version = navigationVersion;
        var listing = entries;
        e.Handled = true;
        string member = e.Column.SortMemberPath;
        if (string.IsNullOrEmpty(member)) { view.CustomSort = null; return; }
        // 分页状态下先取回全部条目，避免只对当前页排序造成顺序错乱。
        if (!allLoaded)
        {
            SetStatus("正在加载全部条目…", "MutedBrush");
            if (!await LoadAllPagesAsync()) return;
        }
        if (version != navigationVersion || !ReferenceEquals(listing, entries)) return;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var column in FileGrid.Columns) column.SortDirection = null;
        view.CustomSort = new RemoteEntryComparer(member, direction);
        e.Column.SortDirection = direction;
    }
    public RemoteBrowser()
    {
        InitializeComponent();
        ngProgress.MachineStatusChanged += () =>
        {
            foreach (var node in FolderTree.Items.OfType<TreeViewItem>())
                RemoteTreeHelper.UpdateMachineStatus(node, ngProgress);
        };
        NgOverviewPanel.QueryRequested += async (_, _) =>
        {
            if (client is not null) await ExecuteAsync(ct => RefreshNgOverviewAsync(ct), cancellable: true);
        };
        NgOverviewPanel.ReturnRequested += (_, _) => SetNgOverviewVisible(false);
        NgOverviewPanel.BatchOpenRequested += async (_, request) =>
        {
            if (request.SessionVersion == connectionVersion) await OpenAnnotationAsync(BatchEntry(request.Batch));
        };
        NgOverviewPanel.BatchCopyRequested += async (_, request) =>
        {
            if (request.SessionVersion == connectionVersion && CanOpenAnnotation)
                await CopyToClipboardAsync(BatchEntry(request.Batch));
        };
        NgOverviewPanel.DayAnnotationRequested += async (_, request) =>
        {
            if (request.SessionVersion == connectionVersion && CanOpenAnnotation
                && ngProgress.Days.FirstOrDefault(day => day.Date.Date == request.Date) is { } day)
                await ExecuteAsync(ct => StartContinuousAnnotationAsync(request.Date, day.Batches, ct), cancellable: true);
        };
        NgOverviewPanel.PageAnnotationRequested += async (_, request) =>
        {
            if (request.SessionVersion == connectionVersion && CanOpenAnnotation)
                await ExecuteAsync(ct => StartContinuousAnnotationAsync(null, request.Batches, ct), cancellable: true);
        };
        viewers.AnnotationWindowChanged += UpdateAnnotateButton;
        navigation.PageReceived += page => annotationWorkflow?.ApplyListingRows(page);
        busyIndicatorTimer.Tick += (_, _) => DisplayBusyIndicator();
        ((ContextMenu)FindResource("ColumnSettingsMenu")).Opened += ColumnSettings_Opened;
        FileGrid.Columns[0].SortDirection = ListSortDirection.Ascending;
        var style = new Style(typeof(DataGridRow), FileGrid.RowStyle);
        style.Setters.Add(new EventSetter(ContextMenuOpeningEvent, new ContextMenuEventHandler(Row_ContextMenuOpening)));
        style.Setters.Add(new EventSetter(PreviewMouseRightButtonDownEvent, new MouseButtonEventHandler(Row_RightClick)));
        // 占位菜单确保 WPF 会引发 ContextMenuOpening；打开时按当前行生成真实菜单。
        style.Setters.Add(new Setter(ContextMenuProperty, new ContextMenu()));
        FileGrid.RowStyle = style;
        UpdateEmptyState();
        BuildLocalFilters(FilterHost, FilterRightHost);
        ShowDisconnectedPath();
        FileGrid.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Grid_MouseLeftButtonDown), true);
        FileGrid.AddHandler(PreviewMouseMoveEvent, new MouseEventHandler(Grid_MouseMove), true);
        FileGrid.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(Grid_MouseLeftButtonUp), true);
        FileGrid.SelectionChanged += (_, _) =>
        {
            UpdateItemCount();
            UpdateAnnotateButton();
        };
        UpdateAnnotateButton();
        Loaded += Browser_Loaded;
        Unloaded += Browser_Unloaded;
    }
    public async Task ConnectAsync(RemoteFileClient endpoint, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (busy) throw new IOException("当前操作尚未结束，请稍后重新连接");
        dayAnnotationSession?.Stop("连接已切换，请关闭窗口后重新开始连续标注");
        int connection = ++connectionVersion;
        NgOverviewPanel.SessionVersion = connection;
        ngProgress.CancelReconcile();
        annotationWorkflow?.Dispose();
        annotationWorkflow = new(endpoint);
        client = endpoint;
        connectionToken = ct;
        navigation.SetClient(new RemoteDirectoryClient(endpoint));
        ProtocolWarning = null;
        navigation.InvalidateCache();
        foreach (var column in FileGrid.Columns) column.SortDirection = null;
        FileGrid.Columns[0].SortDirection = ListSortDirection.Ascending;
        try
        {
            var hello = await endpoint.CallAsync(new("hello"), ct);
            if (connection != connectionVersion) return;
            if (hello.Protocol > 0 && hello.Protocol != RemoteProtocol.Version)
                ProtocolWarning = $"客户端协议 v{RemoteProtocol.Version}，服务端协议 v{hello.Protocol}，请更新两端";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            if (connection != connectionVersion) return;
            ProtocolWarning = "服务端不支持版本握手，可能为旧版本，请更新服务端";
            Log.Warning(ex, "远程文件服务端版本握手失败");
        }
        ct.ThrowIfCancellationRequested();
        await NavigateAsync("", true, ct);
    }
    public void Disconnect()
    {
        dayAnnotationSession?.Stop("连接已断开，请重新连接后开始连续标注");
        connectionVersion++;
        NgOverviewPanel.SessionVersion = connectionVersion;
        annotationWorkflow?.Dispose();
        annotationWorkflow = null;
        dragArmed = false;
        dragSelection = null;
        operations.Cancel();
        client = null;
        ProtocolWarning = null;
        navigation.SetClient(null);
        scrollResetPending = false;
        navigation.InvalidateCache();
        FolderTree.Items.Clear();
        FileGrid.ItemsSource = null;
        FileGrid.SelectionMode = DataGridSelectionMode.Extended;
        ShowDisconnectedPath();
        UpdateItemCount();
        HideBusy();
        HideProgress();
        SetStatus("尚未连接", "MutedBrush");
        UpdateEmptyState();
        UpdateAnnotateButton();
    }
    private RemoteFileClient Endpoint => client ?? throw new IOException("请先连接服务端");
    private Task NavigateAsync(string path, bool rebuild = false, CancellationToken ct = default, bool revealReturnedFolder = false) =>
        NavigateCoreAsync(path, rebuild, ct, revealReturnedFolder, 0);

    private async Task NavigateCoreAsync(string path, bool rebuild, CancellationToken ct, bool revealReturnedFolder, int historyOffset, bool openOverview = false)
    {
        var navigationTime = Stopwatch.StartNew();
        bool ownedBusy = !busy;
        string progress = "正在打开 " + (path.Split('/').LastOrDefault(part => part.Length > 0) ?? "共享目录") + "…";
        if (ownedBusy) StartBusyIndicator(progress);
        else BusyText.Text = progress;
        int? appliedVersion = null;
        try
        {
            var endpoint = Endpoint;
            string previous = directory;
            var response = await navigation.NavigateAsync(path, listFilter, ct, historyOffset);
            if (response is null || !ReferenceEquals(client, endpoint)) return;
            int version = navigationVersion;
            appliedVersion = version;
            Log.Debug("目录列表已返回；路径 {RemoteDirectory}，耗时 {ElapsedMs} ms", path, navigationTime.ElapsedMilliseconds);
            if (!string.Equals(previous, path, StringComparison.Ordinal))
            {
                foreach (var column in FileGrid.Columns) column.SortDirection = null;
                FileGrid.Columns[0].SortDirection = ListSortDirection.Ascending;
            }
            var nameDirection = FileGrid.Columns[0].SortDirection;
            scrollResetPending = false;
            annotationWorkflow?.ResetListing();
            FileGrid.SelectionMode = IsDateDirectory(path) ? DataGridSelectionMode.Single : DataGridSelectionMode.Extended;
            FileGrid.ItemsSource = entries;
            if (nameDirection is { } direction && CollectionViewSource.GetDefaultView(entries) is ListCollectionView view)
            {
                view.CustomSort = new RemoteEntryComparer("Name", direction);
                FileGrid.Columns[0].SortDirection = direction;
            }
            // 返回上一级时定位到刚才所在的文件夹；其他目录切换回到顶部，同目录刷新保留位置。
            bool movedUp = revealReturnedFolder && !string.IsNullOrEmpty(previous) && string.Equals(ParentPath(previous), path, StringComparison.Ordinal);
            bool resetScroll = !string.Equals(previous, path, StringComparison.Ordinal);
            if (movedUp)
            {
                var anchor = entries.FirstOrDefault(e => e.Path == previous && e.IsDirectory);
                while (anchor is null && !allLoaded)
                {
                    int before = entries.Count;
                    await LoadMoreAsync(ct);
                    if (version != navigationVersion) return;
                    if (entries.Count == before) break;
                    anchor = entries.FirstOrDefault(e => e.Path == previous && e.IsDirectory);
                }
                if (anchor is not null)
                {
                    SelectAndReveal(anchor);
                    resetScroll = false;
                }
            }
            UpdatePath(response);
            UpdateItemCount();
            if (response.Warning is not null) SetStatus(response.Warning, "WarningBrush");
            string statusBeforeSync = StatusText.Text;
            UpdateEmptyState();
            Log.Debug("目录首屏已绑定；路径 {RemoteDirectory}，累计耗时 {ElapsedMs} ms", path, navigationTime.ElapsedMilliseconds);
            if (rebuild || FolderTree.Items.Count == 0)
            {
                rebuilding = true;
                try
                {
                    FolderTree.Items.Clear();
                    var root = MakeNode(new(response.RootName ?? "共享根目录", "", true, 0, default, default));
                    var children = await UnfilteredEntriesAsync(path, ct);
                    if (version != navigationVersion) return;
                    RemoteTreeHelper.SetChildren(root, children, MakeNode);
                    root.IsExpanded = true;
                    FolderTree.Items.Add(root);
                }
                finally { rebuilding = false; }
            }
            else if (RemoteTreeHelper.FindNode(FolderTree.Items, path) is TreeViewItem { IsExpanded: true } node)
            {
                // 目录树始终展示未过滤的完整内容，过滤只作用于右侧列表；折叠的节点不预加载。
                var children = await UnfilteredEntriesAsync(path, ct);
                if (version != navigationVersion) return;
                RemoteTreeHelper.SetChildren(node, children, MakeNode);
            }
            // 双击文件夹、点面包屑、退格或“上一级”切换目录后，把树的选中项同步到当前目录。
            BusyText.Text = "正在同步目录位置…";
            await SyncTreeSelectionAsync(path);
            if (version != navigationVersion) return;
            BusyText.Text = "正在读取标注状态…";
            await RefreshAnnotationStatusAsync(path, ct);
            if (version != navigationVersion) return;
            BusyText.Text = "正在读取 NG 进度…";
            await UpdateNgOverviewAsync(path, ct, openOverview);
            if (version != navigationVersion) return;
            if (resetScroll) await ResetFileScrollAsync();
            if (response.Warning is null && StatusText.Text == statusBeforeSync)
                SetStatus(entries.Count == 0 ? EmptyTextFor(directory) : "就绪", "MutedBrush");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested
            && (client is null || appliedVersion is int applied && applied != navigationVersion)) { }
        finally
        {
            if (ownedBusy) HideBusy();
            Log.Debug("目录导航收尾完成；路径 {RemoteDirectory}，总耗时 {ElapsedMs} ms", path, navigationTime.ElapsedMilliseconds);
        }
    }
    private void UpdateItemCount()
    {
        UpdateFileCommands();
        int? count = client is not null && FileGrid.Visibility == Visibility.Visible
            ? Math.Max(totalCount, entries.Count) : null;
        SelectionCountChanged?.Invoke(FileGrid.SelectedItems.Count, count);
    }
    // 目录树始终使用未过滤结果，且不受分页影响；结果短时间缓存，避免来回切换时重复请求。
    private Task<RemoteEntry[]> UnfilteredEntriesAsync(string path, CancellationToken ct) => navigation.GetUnfilteredAsync(path, ct);
    private async Task LoadMoreAsync(CancellationToken ct = default)
    {
        int version = navigationVersion;
        try
        {
            await navigation.LoadMoreAsync(ct);
            if (version != navigationVersion) return;
            UpdateItemCount();
            UpdateEmptyState();
            if (CollectionViewSource.GetDefaultView(entries) is ListCollectionView view && view.CustomSort is not null) view.Refresh();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (version != navigationVersion) return;
            Log.Warning(ex, "加载更多条目失败；目录 {RemoteDirectory}", directory);
            SetStatus("加载更多失败：" + ex.Message, "DangerBrush");
        }
    }
    private async Task<bool> LoadAllPagesAsync()
    {
        int version = navigationVersion;
        var listing = entries;
        while (!allLoaded && client is not null && version == navigationVersion && ReferenceEquals(listing, entries))
        {
            int before = entries.Count;
            await LoadMoreAsync();
            if (entries.Count == before) break;
        }
        return version == navigationVersion && ReferenceEquals(listing, entries) && allLoaded;
    }
    private void FileScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (scrollResetPending || busy || !pageLoad.IsCompleted || allLoaded) return;
        // 更换列表会改变滚动范围并压缩旧偏移量；这种布局事件不能当成向下滚动。
        if (!ReferenceEquals(e.OriginalSource, sender) || e.VerticalChange <= 0 || e.ExtentHeightChange != 0) return;
        double prefetch = Math.Min(200, e.ViewportHeight);
        if (e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - prefetch) return;
        _ = LoadMoreAsync();
    }
    private void ShowDisconnectedPath()
    {
        ngProgress.Reset();
        NgOverviewPanel.ResetResult("");
        SetNgOverviewVisible(false);
        PathBreadcrumbHelper.ShowDisconnected(Breadcrumb, ThemeBrush("MutedBrush"));
        fullDirectoryPath = null;
        CopyPathButton.IsEnabled = false;
        BreadcrumbScroll.ScrollToLeftEnd();
    }
    private void UpdatePath(RemoteResponse response)
    {
        string rootName = response.RootName ?? "共享根目录";
        fullDirectoryPath = PathBreadcrumbHelper.Render(
            this,
            Breadcrumb,
            rootName,
            directory,
            Endpoint.Host,
            Endpoint.Port,
            ThemeBrush("SubtleBrush"),
            (path, rebuild) => ExecuteAsync(() => NavigateAsync(path, rebuild)));
        CopyPathButton.IsEnabled = true;
        // 出现横向滚动条时默认停在最左，当前目录会被藏起来；等布局完成再滚到最右。
        Dispatcher.BeginInvoke(new Action(() => BreadcrumbScroll.ScrollToRightEnd()), DispatcherPriority.Loaded);
    }
    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (fullDirectoryPath is null) return;
        try
        {
            Clipboard.SetText(fullDirectoryPath);
            SetStatus("已复制完整路径", "SuccessBrush");
        }
        catch (ExternalException ex)
        {
            Log.Warning(ex, "复制完整路径失败");
            SetStatus("无法访问剪贴板，请重试", "WarningBrush");
        }
    }

    private void ColumnSettings_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        menu.Items.Clear();
        foreach (var column in new[] { CreatedTimeColumn, ModifiedTimeColumn })
        {
            var item = new MenuItem
            {
                Header = column.Header,
                IsCheckable = true,
                IsChecked = column.Visibility == Visibility.Visible,
                StaysOpenOnClick = true
            };
            item.Click += (_, _) => column.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
            menu.Items.Add(item);
        }
    }
    private void UpdateEmptyState()
    {
        bool connected = client != null;
        EmptyState.Visibility = connected && entries.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = connected ? EmptyTextFor(directory) : "连接后可浏览共享目录";
        EmptyUploadButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
    }
    private string EmptyTextFor(string path) => localEmptyText?.Invoke(path) ?? "此文件夹为空";
    private void SelectAndReveal(RemoteEntry entry)
    {
        // 列表刚换过 ItemsSource，先强制布局再选中，否则 SelectedItem 赋值会被忽略。
        int version = navigationVersion;
        FileGrid.UpdateLayout();
        FileGrid.SelectedItem = entry;
        FileGrid.ScrollIntoView(entry);
        // 等新列表完成布局后再定位一次；若期间又切换了目录，这次延迟定位必须作废，
        // 否则会覆盖后续选择（例如右键其它行）。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (version != navigationVersion || !entries.Contains(entry)) return;
            FileGrid.SelectedItem = entry;
            FileGrid.ScrollIntoView(entry);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private Task ResetFileScrollAsync()
    {
        fileScroll ??= FindVisualChild<ScrollViewer>(FileGrid);
        if (fileScroll is null) return Task.CompletedTask;
        int version = navigationVersion;
        scrollResetPending = true;
        // 滚动定位是界面收尾，不应让整个导航等待 ContextIdle 才解除操作锁。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (version != navigationVersion || fileScroll is not { } scroll) return;
                if (FileGrid.IsVisible && FileGrid.Items.Count > 0)
                    FileGrid.ScrollIntoView(FileGrid.Items[0]);
                scroll.ScrollToVerticalOffset(0);
                if (FileGrid.IsVisible) FileGrid.UpdateLayout();
            }
            catch (Exception ex) { Log.Debug(ex, "目录滚动复位失败；目录 {RemoteDirectory}", directory); }
            finally { if (version == navigationVersion) scrollResetPending = false; }
        }), DispatcherPriority.Loaded);
        return Task.CompletedTask;
    }
    private static T? FindVisualChild<T>(DependencyObject parent, Predicate<T>? predicate = null) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match && (predicate is null || predicate(match))) return match;
            if (FindVisualChild<T>(child, predicate) is { } nested) return nested;
        }
        return null;
    }
    // 由本地个性化扩展实现；未实现时界面不显示额外过滤控件。
    // host = 工具栏左侧的动作区，filters = 右侧紧邻标注按钮的过滤区。
    partial void BuildLocalFilters(StackPanel host, StackPanel filters);
    // 过滤值变化后重新加载右侧列表；目录树不受影响。
    private async void SetLocalFilter(string? value)
    {
        if (string.Equals(listFilter, value, StringComparison.Ordinal)) return;
        if (value == "ng" && client is not null)
        {
            await EnterNgAsync(openOverview: false);
            return;
        }
        listFilter = value;
        if (client is null) return;
        await ExecuteAsync(async () =>
        {
            await NavigateAsync(directory);
            // 同目录的过滤条件变化也需要回到顶部。
            await ResetFileScrollAsync();
        });
    }
    // 逐级展开并加载，直到目标目录出现在树里，再把高亮移到它上面。
    // 只展开到目标目录本身，不预加载它下面的子目录，避免一次导航拉取整棵树。
    private async Task SyncTreeSelectionAsync(string path)
    {
        if (rebuilding) return;
        int version = navigationVersion;
        var node = RemoteTreeHelper.FindNode(FolderTree.Items, path);
        if (node is null && path.Length > 0)
        {
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            string walked = "";
            TreeViewItem? parent = FolderTree.Items.OfType<TreeViewItem>().FirstOrDefault();
            syncingTree = true;
            try
            {
                for (int i = 0; i < parts.Length && parent is not null; i++)
                {
                    string child = walked.Length == 0 ? parts[i] : walked + "/" + parts[i];
                    if (!parent.IsExpanded)
                    {
                        // 展开会触发 Expanded 处理器，但 syncingTree 为真，它不会重复拉取；
                        // 这里直接填充子项，保证紧接着就能找到下一级节点。注意加载的是父目录的内容。
                        parent.IsExpanded = true;
                        var children = await UnfilteredEntriesAsync(walked, CancellationToken.None);
                        if (version != navigationVersion) return;
                        RemoteTreeHelper.SetChildren(parent, children, MakeNode);
                    }
                    node = RemoteTreeHelper.FindNode(parent.Items, child);
                    walked = child;
                    parent = node;
                }
            }
            finally { syncingTree = false; }
        }
        if (node is null) return;
        suppressTreeSelected = true;
        try
        {
            node.IsSelected = true;
            node.BringIntoView();
        }
        finally { suppressTreeSelected = false; }
    }
    private TreeViewItem MakeNode(RemoteEntry entry)
    {
        bool filesRoot = FilesNavigation.Visibility == Visibility.Visible && entry.Path.Length == 0;
        var node = new TreeViewItem { Header = RemoteTreeHelper.CreateNodeHeader(this, entry, filesRoot), Tag = entry };
        RemoteTreeHelper.UpdateMachineStatus(node, ngProgress);
        if (filesRoot) node.Template = (ControlTemplate)FindResource("FilesTreeRoot");
        // 菜单按需创建，避免每次加载数百节点时在 UI 线程预建所有菜单。
        node.ContextMenu = new ContextMenu();
        node.ContextMenuOpening += (_, e) =>
        {
            var target = e.OriginalSource as TreeViewItem ?? ItemsControl.ContainerFromElement(null, e.OriginalSource as DependencyObject);
            if (!ReferenceEquals(target, node)) return;
            node.ContextMenu = BuildMenu(entry);
            if (node.ContextMenu is null) e.Handled = true;
        };
        node.PreviewMouseRightButtonDown += (_, e) =>
        {
            // 菜单绑定点击节点，保持当前目录，避免弹出菜单前触发异步目录导航。
            if (!ReferenceEquals(ItemsControl.ContainerFromElement(null, e.OriginalSource as DependencyObject), node)) return;
            e.Handled = true;
        };
        if (entry.IsDirectory)
        {
            node.Items.Add("加载中……");
            node.Expanded += async (sender, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, node) || rebuilding || syncingTree) return;
                if (node.Items.Count != 1 || node.Items[0] is not string || !loadingTreeNodes.Add(node)) return;
                var endpoint = client;
                string progress = "正在展开 " + entry.Name + "…";
                node.Items[0] = "正在读取目录…";
                if (!IsBusy) SetStatus(progress);
                var elapsed = Stopwatch.StartNew();
                try
                {
                    var children = await UnfilteredEntriesAsync(entry.Path, CancellationToken.None);
                    if (ReferenceEquals(client, endpoint) && ReferenceEquals(RemoteTreeHelper.FindNode(FolderTree.Items, entry.Path), node))
                        RemoteTreeHelper.SetChildren(node, children, MakeNode);
                }
                catch (OperationCanceledException)
                {
                    if (ReferenceEquals(client, endpoint) && ReferenceEquals(RemoteTreeHelper.FindNode(FolderTree.Items, entry.Path), node))
                    {
                        node.Items.Clear(); node.Items.Add("目录已更新，折叠后重试");
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "展开目录失败；路径 {RemoteDirectory}", entry.Path);
                    if (ReferenceEquals(client, endpoint) && ReferenceEquals(RemoteTreeHelper.FindNode(FolderTree.Items, entry.Path), node))
                    {
                        node.Items.Clear(); node.Items.Add("加载失败，折叠后重试");
                        if (!IsBusy) SetStatus("展开目录失败：" + ex.Message, "WarningBrush");
                    }
                }
                finally
                {
                    loadingTreeNodes.Remove(node);
                    if (StatusText.Text == progress) SetStatus("就绪");
                    Log.Debug("目录树展开结束；路径 {RemoteDirectory}，耗时 {ElapsedMs} ms", entry.Path, elapsed.ElapsedMilliseconds);
                }
            };
        }
        return node;
    }
    private void TreeExpander_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { TemplatedParent: TreeViewItem node }) return;
        node.Focus();
        node.IsSelected = true;
    }
    private async void Tree_Selected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // 代码同步高亮时不能再触发一次导航，否则树和列表会来回跳。
        if (rebuilding || suppressTreeSelected) return;
        if (e.NewValue is not TreeViewItem { Tag: RemoteEntry entry } || !entry.IsDirectory) return;
        if (string.Equals(entry.Path, directory, StringComparison.Ordinal)) return;
        await ExecuteAsync(() => NavigateAsync(entry.Path));
    }
    private async void Tree_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FolderTree.SelectedItem is TreeViewItem { Tag: RemoteEntry entry } && !entry.IsDirectory)
            await ExecuteAsync(() => OpenAsync(entry));
    }
    private async void Grid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(FileGrid, e.OriginalSource as DependencyObject) is DataGridRow row && row.Item is RemoteEntry entry)
            await ExecuteAsync(() => OpenAsync(entry));
    }
    public async Task OpenAsync(RemoteEntry entry)
    {
        Log.Information("打开远程文件；路径 {RemotePath}，类型 {Kind}", entry.Path, entry.Kind);
        if (entry.IsDirectory) { await NavigateAsync(entry.Path); return; }
        bool ownsIndicator = !busy;
        if (ownsIndicator) ShowBusy("正在打开文件…");
        else BusyText.Text = "正在打开文件…";
        try
        {
            var endpoint = Endpoint;
            Window viewer;
            if (entry.IsText)
            {
                var elapsed = Stopwatch.StartNew();
                BusyText.Text = "正在读取文本…";
                var response = await Task.Run(() => endpoint.CallAsync(new("text", entry.Path)));
                if (!ReferenceEquals(client, endpoint)) return;
                // 大文本赋值和首屏布局必须在 UI 线程上完成，先让等待提示获得一次绘制机会。
                if (entry.Length >= LargeTextThreshold || response.Text?.Length >= LargeTextThreshold
                    || elapsed.Elapsed >= BusyIndicatorDelay)
                {
                    BusyText.Text = "正在准备文本查看器…";
                    DisplayBusyIndicator();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (!ReferenceEquals(client, endpoint)) return;
                }
                viewer = new TextViewer(endpoint, entry.Path, response);
            }
            else if (entry.IsImage)
            {
                string parent = ParentPath(entry.Path);
                var siblings = (await endpoint.CallAsync(new("list", parent))).Entries ?? [];
                var imageViewer = new ImageViewer(endpoint, siblings.Where(e => e.IsImage).OrderBy(e => e.CreatedUtc).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray(), entry.Path, connectionToken: connectionToken);
                viewers.ShowImage(imageViewer, Window.GetWindow(this), path => RestoreViewedImageAsync(endpoint, parent, path));
                SetStatus("已打开 " + entry.Name, "MutedBrush");
                return;
            }
            else if (entry.IsExe) viewer = new ProcessViewer(endpoint, entry.Path);
            else { SetStatus("此文件类型暂不提供预览或编辑：" + entry.Kind, "MutedBrush"); return; }
            viewers.Show(viewer, Window.GetWindow(this));
            SetStatus("已打开 " + entry.Name, "MutedBrush");
        }
        finally { if (ownsIndicator) HideBusy(); }
    }
    private async Task RestoreViewedImageAsync(RemoteFileClient endpoint, string parent, string imagePath)
    {
        if (!IsLoaded || !ReferenceEquals(client, endpoint) || !string.Equals(directory, parent, StringComparison.Ordinal)) return;

        int version = navigationVersion;
        var entry = entries.FirstOrDefault(item => item.Path == imagePath);
        while (entry is null && !allLoaded)
        {
            int before = entries.Count;
            await LoadMoreAsync();
            if (!IsLoaded || version != navigationVersion || !ReferenceEquals(client, endpoint) || entries.Count == before) return;
            entry = entries.FirstOrDefault(item => item.Path == imagePath);
        }
        if (entry is not null) SelectAndReveal(entry);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshDirectoryAsync();
    internal Task RefreshDirectoryAsync() => ExecuteAsync(async () =>
    {
        // 刷新会丢弃未过滤缓存，确保目录树看到服务端最新内容。
        navigation.InvalidateCache();
        // 根目录重建可移除树中的过期节点；目录内刷新只更新当前节点。
        await NavigateAsync(directory, directory.Length == 0);
    });
    private async void Parent_Click(object sender, RoutedEventArgs e) => await ExecuteAsync(() => NavigateAsync(ParentPath(directory), revealReturnedFolder: true));
    private static string ParentPath(string path) { int index = path.LastIndexOf('/'); return index < 0 ? "" : path[..index]; }
    private void Browser_Loaded(object sender, RoutedEventArgs e)
    {
        hostWindow = Window.GetWindow(this);
        if (!scrollHooked)
        {
            fileScroll ??= FindVisualChild<ScrollViewer>(FileGrid);
            if (fileScroll is not null) { fileScroll.ScrollChanged += FileScroll_ScrollChanged; scrollHooked = true; }
        }
        if (hostWindow is null) return;
        hostWindow.PreviewKeyDown -= HostWindow_PreviewKeyDown;
        hostWindow.PreviewKeyDown += HostWindow_PreviewKeyDown;
    }
    private void Browser_Unloaded(object sender, RoutedEventArgs e)
    {
        dayAnnotationSession?.Stop("浏览器已关闭，连续标注已停止");
        ngProgress.CancelReconcile();
        annotationWorkflow?.InvalidateRevocations();
        HideBusy();
        if (fileScroll is not null) { fileScroll.ScrollChanged -= FileScroll_ScrollChanged; fileScroll = null; }
        scrollHooked = false;
        if (hostWindow is null) return;
        hostWindow.PreviewKeyDown -= HostWindow_PreviewKeyDown;
        hostWindow = null;
    }
    private async void HostWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsForegroundPage || !IsVisible) return;
        if (dragInProgress) { e.Handled = true; return; }
        if (e.Key == Key.System && Keyboard.Modifiers == ModifierKeys.Alt && Keyboard.FocusedElement is not TextBox)
        {
            var button = e.SystemKey switch { Key.Left => HistoryBack, Key.Right => HistoryForward, _ => null };
            if (button is not { IsVisible: true, IsEnabled: true }) return;
            e.Handled = true;
            History_Click(button, e);
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key is Key.A or Key.C)
        {
            // 输入框里的 Ctrl+A/C 继续用于编辑文字。
            if (!FileGrid.IsVisible || Keyboard.FocusedElement is TextBox) return;
            if (!FileArea.IsMouseOver && !FileGrid.IsKeyboardFocusWithin) return;
            if (e.Key == Key.A)
            {
                e.Handled = true;
                await SelectAllAsync();
                return;
            }
            var selected = FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray();
            if (selected.Length == 0) return;
            e.Handled = true;
            await CopyToClipboardAsync(selected);
            return;
        }
        if (e.Key != Key.Back) return;
        // 连续退格导航期间焦点可能被禁用移走，此时仍然把退格当作“上一级”。
        if (navigatingUp)
        {
            e.Handled = true;
            await HandleBackspaceAsync();
            return;
        }
        // 输入框里的退格仍然用于编辑文字，不触发目录返回。
        if (Keyboard.FocusedElement is TextBox) return;
        // 与资源管理器一致：只要鼠标在右侧文件区域，或列表获得焦点，退格就返回上一级。
        if (!FileArea.IsMouseOver && !FileGrid.IsKeyboardFocusWithin) return;
        e.Handled = true;
        await HandleBackspaceAsync();
    }
    private async void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 窗口级的 PreviewKeyDown 已经处理过（隧道先到窗口），这里不能再执行一次，
        // 否则退格会连退两级。
        if (e.Handled) return;
        if (e.Key == Key.A && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            await SelectAllAsync();
            return;
        }
        if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            var selected = FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray();
            if (selected.Length == 0) return;
            e.Handled = true;
            await CopyToClipboardAsync(selected);
            return;
        }
        if (e.Key != Key.Back) return;
        e.Handled = true;
        await HandleBackspaceAsync();
    }
    // NG 过滤是否开启（本地个性化过滤器把 listFilter 设为 "ng"）。
    private CheckBox? ngFilterToggle { get; set; }
    private bool NgFilterEnabled => string.Equals(listFilter, "ng", StringComparison.OrdinalIgnoreCase)
        || (FilesNavigation.Visibility == Visibility.Visible && NgOverviewPanel.Visibility == Visibility.Visible && IsEquipmentRoot(directory));
    private bool CanOpenAnnotation => !IsBusy && client is not null && annotationWindow is null;

    private async Task UpdateNgOverviewAsync(string path, CancellationToken ct, bool openOverview)
    {
        if ((!openOverview && !NgFilterEnabled) || !IsEquipmentRoot(path))
        {
            ngProgress.Reset();
            NgOverviewPanel.ResetResult("");
            SetNgOverviewVisible(false);
            return;
        }

        if (!string.Equals(ngOverviewPath, path, StringComparison.Ordinal))
        {
            ngProgress.SetPath(path);
            NgOverviewPanel.ResetResult("");
            NgOverviewPanel.EnsureDefaultDates(DateTime.Today);
            SetNgOverviewVisible(true);
        }
        if (NgOverviewPanel.Visibility == Visibility.Visible) await RefreshNgOverviewAsync(ct);
    }

    private void SetNgOverviewVisible(bool visible)
    {
        if (visible && NgOverviewPanel.Visibility != Visibility.Visible) NgOverviewPanel.SetDetails(false);
        NgOverviewPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        var fileVisibility = visible ? Visibility.Collapsed : Visibility.Visible;
        FileGrid.Visibility = fileVisibility;
        AnnotateButton.Visibility = fileVisibility;
        UpdateFilesChromePlacement();
        UpdateNgShortcut();
        UpdateItemCount();
    }

    private static bool IsEquipmentRoot(string path)
    {
        if (path.EndsWith("/SaveImages", StringComparison.OrdinalIgnoreCase)) path = ParentPath(path);
        return path.Split('/').Last().StartsWith("A6", StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateNgShortcut()
    {
        bool hasSidebar = FilesNavigation.Visibility == Visibility.Visible && SidebarPane.Visibility == Visibility.Visible;
        StartAnnotationCommand.Visibility = !hasSidebar && FilesNavigation.Visibility == Visibility.Visible
            && NgShortcut.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        NgOverviewOpenButton.Visibility = FilesNavigation.Visibility != Visibility.Visible && NgOverviewPanel.Visibility != Visibility.Visible
            && ngOverviewPath is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BrowseShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (!busy && client is not null) SetNgOverviewVisible(false);
    }

    private async void NgShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy || client is null || NgOverviewPanel.Visibility == Visibility.Visible) return;
        if (ngOverviewPath == directory) NgOverviewOpen_Click(sender, e);
        else await EnterNgAsync(openOverview: true);
    }

    private Task EnterNgAsync(bool openOverview) => ExecuteAsync(async ct =>
    {
        // 只有旧版工具栏使用列表过滤，开始标注独立查询批次，返回时保持完整文件列表。
        if (!openOverview)
        {
            listFilter = "ng";
            if (ngFilterToggle is not null) ngFilterToggle.IsChecked = true;
        }

        string target = directory;
        while (target.Length > 0 && !IsEquipmentRoot(target)) target = ParentPath(target);
        if (target.Length == 0)
        {
            // 使用当前列表顺序。机型分组（如 616）下还有一层机台目录。
            var first = FileGrid.Items.OfType<RemoteEntry>().FirstOrDefault(item => item.IsDirectory);
            if (first is null)
            {
                await NavigateAsync(directory, ct: ct);
                SetStatus("当前目录没有可进入的文件夹。", "MutedBrush");
                return;
            }
            target = first.Path;
            if (!IsEquipmentRoot(target))
            {
                var children = await UnfilteredEntriesAsync(target, ct);
                target = children.FirstOrDefault(item => item.IsDirectory && IsEquipmentRoot(item.Path))?.Path ?? target;
            }
        }
        else if (!openOverview)
        {
            // 日期和批次内手动勾选仍只过滤当前列表。
            target = directory;
        }

        bool sameDirectory = target == directory;
        if (openOverview && !IsEquipmentRoot(target))
        {
            SetStatus("当前目录下未找到 A6 机台。", "MutedBrush");
            return;
        }
        await NavigateCoreAsync(target, false, ct, false, 0, openOverview);
        if (sameDirectory) await ResetFileScrollAsync();
    });

    private async void NgOverviewOpen_Click(object sender, RoutedEventArgs e)
    {
        if (ngOverviewPath is null || busy) return;
        SetNgOverviewVisible(true);
        await ExecuteAsync(ct => RefreshNgOverviewAsync(ct), cancellable: true);
    }

    private async Task RefreshNgOverviewAsync(CancellationToken ct, bool background = false)
    {
        if (!background) ngProgress.CancelReconcile();
        if (ngOverviewPath is not { } path || NgOverviewPanel.Visibility != Visibility.Visible) return;
        string startText = NgOverviewPanel.StartText.Trim();
        string endText = NgOverviewPanel.EndText.Trim();
        var endpoint = Endpoint;
        int connection = connectionVersion;
        int version = navigationVersion;
        bool Current() => connection == connectionVersion && ReferenceEquals(client, endpoint) && version == navigationVersion
            && path == ngOverviewPath && NgOverviewPanel.Visibility == Visibility.Visible && NgOverviewPanel.IsLoaded
            && startText == NgOverviewPanel.StartText.Trim() && endText == NgOverviewPanel.EndText.Trim();
        bool loaded = await ngProgress.QueryAsync(startText, endText, endpoint.GetNgOverviewAsync, ct, Current, background,
            endpoint.GetAnnotationStatisticsAsync, endpoint.GetPendingMachinesAsync);
        if (!Current()) return;
        if (background && !loaded) return;
        NgOverviewPanel.RenderQuery(background);
    }

    private static RemoteEntry BatchEntry(RemoteNgBatch batch) => new(batch.Name, batch.Path, true, 0, default, default);

    private async Task FocusNextNgBatchAsync(string completedFolder)
    {
        if (!ngOverviewHasResult
            || NgOverviewPanel.Visibility != Visibility.Visible) return;
        var next = ngProgress.FindNext(completedFolder);
        if (next is null)
        {
            SetStatus("当前查询范围内的 NG 批次均已标注", "SuccessBrush");
            return;
        }
        var day = ngProgress.Days.FirstOrDefault(item => item.Batches.Any(batch => batch.Path == next.Path));
        if (day is null || !await NgOverviewPanel.FocusBatchAsync(next)) return;
        string prefix = $"下一未标注批次：{day.Date:yyyy.MM.dd} / ";
        const string suffix = "，按 Enter 打开";
        SetStatus(prefix + next.Name + suffix, highlight: prefix.Length..(prefix.Length + next.Name.Length));
    }

    private void UpdateAnnotateButton()
    {
        NgOverviewPanel.IsEnabled = !IsBusy && annotationWindow is null;
        NgOverviewPanel.CanCopyBatch = CanOpenAnnotation;
        var selected = FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray();
        // 标注只针对 NG 的对线：必须勾选「只看NG」，且选中的是日期目录下的批次文件夹。
        bool annotatable = NgFilterEnabled && selected.Length == 1 && IsAnnotatableEntry(selected[0]);
        AnnotateButton.IsEnabled = CanOpenAnnotation && annotatable;
        AnnotateButton.ToolTip = annotationWindow is not null
            ? "请先完成当前标注"
            : annotatable
            ? "为这个对线文件夹添加失败原因分析"
            : !NgFilterEnabled ? "请先勾选「只看NG」"
            : selected.Length > 1 ? "请只选择一个对线文件夹"
            : "请进入 机台/日期 后选择一个对线文件夹";
    }
    private static bool IsAnnotatableEntry(RemoteEntry entry) => entry.IsDirectory
        ? IsBatchFolder(entry.Path)
        : entry.IsImage && IsBatchFolder(ParentPath(entry.Path));
    // 父目录是 yyyyMMdd 的文件夹才是「一次对线」。
    private static bool IsBatchFolder(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2
            && DateTime.TryParseExact(segments[^2], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }
    private static bool IsDateDirectory(string path) => ParentPath(path).Length > 0
        && DateTime.TryParseExact(path[(path.LastIndexOf('/') + 1)..], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    private async void Annotate_Click(object sender, RoutedEventArgs e)
    {
        if (AnnotateButton.IsEnabled && FileGrid.SelectedItem is RemoteEntry entry)
            await OpenAnnotationAsync(entry);
    }
    // 标注窗口：左栏按当前筛选列出批次图片，右栏是失败原因分析表单。
    public Task OpenAnnotationAsync(RemoteEntry entry) => CanOpenAnnotation
        ? ExecuteAsync(() => ShowAnnotationWindowAsync(entry, NgFilterEnabled))
        : Task.CompletedTask;
    private async Task ShowAnnotationWindowAsync(RemoteEntry entry, bool fromNg)
    {
        var workflow = annotationWorkflow;
        if (workflow is null) return;
        var endpoint = Endpoint;
        int version = navigationVersion;
        bool Current() => IsLoaded && ReferenceEquals(annotationWorkflow, workflow) && version == navigationVersion;
        string folder = entry.IsDirectory ? entry.Path : ParentPath(entry.Path);
        var data = await workflow.LoadAsync(navigation, folder, fromNg);
        if (!Current()) return;
        if (data.Images.Length == 0) { SetStatus("该对线文件夹下没有图片", "WarningBrush"); return; }
        string selected = entry.IsDirectory ? data.Images[0].Path : entry.Path;
        if (entry.IsDirectory && data.Context is { HasAnnotations: true, HistoryReadError: null } context)
        {
            var annotated = data.Images.FirstOrDefault(image => context.GetImageHistory(image.Name).Count > 0);
            if (annotated is not null) selected = annotated.Path;
        }
        if (!data.Images.Any(image => image.Path == selected)) { SetStatus("图片已从目录移除，请刷新后重试", "WarningBrush"); return; }

        var window = new ImageViewer(endpoint, data.Images, selected, data.Context, connectionToken);
        string? overview = ngOverviewPath;
        string from = NgOverviewPanel.StartText, to = NgOverviewPanel.EndText;
        bool CurrentOverview() => Current() && overview is not null && overview == ngOverviewPath
            && ngOverviewHasResult && from == NgOverviewPanel.StartText && to == NgOverviewPanel.EndText;
        viewers.ShowAnnotation(window, Window.GetWindow(this), () => IsLoaded && IsForegroundPage, closed =>
            ApplyAnnotationOutcomeAsync(closed, workflow, folder, Current, CurrentOverview));
        Log.Information("打开标注窗口；对线文件夹 {RemoteFolder}，图片数 {ImageCount}，标注记录数 {AnnotationCount}",
            folder, data.Images.Length, data.HistoryCount);
        SetStatus("标注：" + Path.GetFileName(folder), "MutedBrush");
    }

    private async Task StartContinuousAnnotationAsync(DateTime? date, IReadOnlyList<RemoteNgBatch> batches, CancellationToken ct)
    {
        var workflow = annotationWorkflow;
        if (workflow is null) return;
        var endpoint = Endpoint;
        int connection = connectionVersion;
        string? overview = ngOverviewPath;
        string from = NgOverviewPanel.StartText, to = NgOverviewPanel.EndText;
        bool Current() => IsLoaded && connection == connectionVersion && ReferenceEquals(client, endpoint)
            && ReferenceEquals(annotationWorkflow, workflow);
        bool CurrentOverview() => Current() && overview == ngOverviewPath && ngOverviewHasResult
            && from == NgOverviewPanel.StartText && to == NgOverviewPanel.EndText;
        var session = new DayAnnotationSession(date, batches, async (batch, token) =>
        {
            if (!Current()) throw new OperationCanceledException("连接已切换");
            var loaded = await workflow.LoadAsync(navigation, batch.Path, fromNg: true, token, fresh: true);
            if (!Current()) throw new OperationCanceledException("连接已切换");
            return loaded;
        });
        dayAnnotationSession = session;
        session.BatchCompleted += batch => UpdateBatch(batch.Path, true);
        bool opened = false;
        try
        {
            using (ct.Register(() => Dispatcher.Invoke(() => session.Stop("连续标注准备已取消"))))
                await session.AdvanceAsync();
            if (!Current() || session.IsStopped) return;
            if (session.CurrentData is not { } data)
            {
                if (session.Error.Length > 0) throw new IOException(session.Message + "：" + session.Error);
                SetStatus(session.Message, "SuccessBrush");
                return;
            }
            var window = new ImageViewer(endpoint, data.Images, data.Images[0].Path, data.Context, connectionToken);
            async Task Advance()
            {
                if (await session.AdvanceAsync() && Current() && session.CurrentData is { } next)
                    await window.SwitchAnnotationBatchAsync(next);
                else if (Current() && session.IsFinished && !session.IsStopped && window.IsVisible)
                {
                    string scope = date is { } day ? $"{session.Equipment} · {day:yyyy.MM.dd}" : session.Equipment;
                    string summary = $"{scope}：{session.Message}";
                    bool complete = session.Remaining == 0;
                    var owner = window.Owner;
                    window.Close();
                    if (!window.IsVisible)
                    {
                        SetStatus(summary, complete ? "SuccessBrush" : "WarningBrush");
                        Toast.Show(owner, summary, complete ? ToastKind.Success : ToastKind.Warning, 4200);
                    }
                }
            }
            window.EnableContinuousAnnotation(session, Advance, async write =>
            {
                if (!Current() || session.IsStopped) return;
                if (write.Kind == AnnotationWriteKind.Submit && write.Saved is { } saved)
                {
                    ApplyWriteToListing(workflow, workflow.RecordSubmission(write.Folder, saved));
                    session.MarkSubmitted(saved);
                    await Advance();
                }
                else
                {
                    if (write.Saved is { } edited) ApplyWriteToListing(workflow, workflow.RecordSubmission(write.Folder, edited));
                    var refreshed = await workflow.LoadAsync(navigation, write.Folder, fromNg: true, fresh: true);
                    if (!Current() || session.IsStopped) return;
                    if (refreshed.Context.HistoryReadError is { } error) throw new IOException(error);
                    session.RefreshCurrent(refreshed);
                    UpdateBatch(write.Folder, refreshed.HistoryCount > 0);
                    await window.SwitchAnnotationBatchAsync(refreshed);
                }
            });
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(dayAnnotationSession, session)) dayAnnotationSession = null;
            };
            viewers.ShowAnnotation(window, Window.GetWindow(this), () => IsLoaded && IsForegroundPage, _ => Task.CompletedTask);
            opened = true;
        }
        finally
        {
            if (!opened)
            {
                session.Dispose();
                if (ReferenceEquals(dayAnnotationSession, session)) dayAnnotationSession = null;
            }
        }
        void UpdateBatch(string folder, bool annotated)
        {
            if (!CurrentOverview()) return;
            ngProgress.InvalidateQueryResponse();
            ngProgress.SetBatchAnnotated(folder, annotated);
            NgOverviewPanel.Render(keepScroll: true);
            ngProgress.QueueReconcile(token => CurrentOverview()
                ? RefreshNgOverviewAsync(token, background: true) : Task.CompletedTask);
        }
    }

    private async Task ApplyAnnotationOutcomeAsync(ImageViewer window, BrowserAnnotationWorkflow workflow, string folder,
        Func<bool> isCurrent, Func<bool> isCurrentOverview)
    {
        if (!isCurrent()) return;
        if (window.AnnotationOutcome == AnnotationWriteKind.Submit && window.SavedAnnotation is { } saved)
        {
            var timer = Stopwatch.StartNew();
            var result = workflow.RecordSubmission(folder, saved);
            ApplyWriteToListing(workflow, result);
            if (isCurrentOverview())
            {
                UpdateOverviewBatch(folder, result.BatchHasAnnotations);
                await FocusNextNgBatchAsync(folder);
            }
            Log.Debug("标注成功到恢复操作耗时 {ElapsedMs} ms；目录 {RemoteDirectory}", timer.ElapsedMilliseconds, folder);
        }
        else if (window.AnnotationOutcome == AnnotationWriteKind.Edit && window.SavedAnnotation is { } edited)
        {
            if (NgFilterEnabled && workflow.ApplyWriteToListing(
                new(folder, edited.ImageName, edited, edited, true), entries, onlyExistingRecord: true))
                FileGrid.Items.Refresh();
        }
        else if (window.AnnotationOutcome == AnnotationWriteKind.Revoke)
        {
            if (isCurrentOverview()) ngProgress.InvalidateQueryResponse();
            var result = await workflow.ReadAfterRevokeAsync(folder, Path.GetFileName(window.CurrentPath));
            if (!isCurrent()) return;
            if (result is not null) ApplyWriteToListing(workflow, result);
            if (isCurrentOverview()) UpdateOverviewBatch(folder, result?.BatchHasAnnotations);
        }

        void UpdateOverviewBatch(string path, bool? annotated)
        {
            ngProgress.InvalidateQueryResponse();
            if (annotated is { } value)
            {
                ngProgress.SetBatchAnnotated(path, value);
                NgOverviewPanel.Render(keepScroll: true);
            }
            ngProgress.QueueReconcile(ct => isCurrentOverview() ? RefreshNgOverviewAsync(ct, background: true) : Task.CompletedTask);
        }
    }

    private void ApplyWriteToListing(BrowserAnnotationWorkflow workflow, BrowserAnnotationWorkflow.WriteResult result)
    {
        if (NgFilterEnabled && workflow.ApplyWriteToListing(result, entries)) FileGrid.Items.Refresh();
    }
    // 只看 NG 时，日期层显示批次状态，批次层显示每张图片的状态。
    private async Task RefreshAnnotationStatusAsync(string path, CancellationToken ct)
    {
        var column = FileGrid.Columns[^1];
        var workflow = annotationWorkflow;
        if (workflow is null) return;
        bool imageList = IsDateDirectory(ParentPath(path));
        bool showStatus = NgFilterEnabled && (imageList || IsDateDirectory(path));
        if (showStatus)
        {
            int version = navigationVersion;
            bool Current() => ReferenceEquals(workflow, annotationWorkflow) && version == navigationVersion && NgFilterEnabled;
            if (!await workflow.LoadListingAsync(path, imageList, Current, ct) || !Current()) return;
            if (workflow.ListingError is { } error) SetStatus(error, "WarningBrush");
        }
        else workflow.ResetListing();
        workflow.ApplyListingRows(entries);
        column.Visibility = showStatus ? Visibility.Visible : Visibility.Collapsed;
        FileGrid.Items.Refresh();
        UpdateAnnotateButton();
    }
    private async Task SelectAllAsync()
    {
        int version = navigationVersion;
        var listing = entries;
        if (FileGrid.SelectionMode == DataGridSelectionMode.Single) return;
        if (!allLoaded)
        {
            SetStatus("正在加载全部条目…", "MutedBrush");
            if (!await LoadAllPagesAsync()) return;
        }
        if (version != navigationVersion || !ReferenceEquals(listing, entries)) return;
        if (FileGrid.SelectionMode == DataGridSelectionMode.Single) return;
        FileGrid.Focus();
        FileGrid.SelectAll();
        SetStatus($"已选择 {FileGrid.SelectedItems.Count} 项", "MutedBrush");
    }
    private async Task HandleBackspaceAsync()
    {
        if (client is null) return;
        if (busy && !navigatingUp) return;
        pendingUp++;
        if (busy) return;
        await DrainUpAsync();
    }
    private async Task DrainUpAsync()
    {
        if (navigatingUp) return;
        navigatingUp = true;
        try
        {
            while (pendingUp > 0 && !string.IsNullOrEmpty(directory))
            {
                pendingUp--;
                await ExecuteAsync(() => NavigateAsync(ParentPath(directory), revealReturnedFolder: true));
                FileGrid.Focus();
            }
            pendingUp = 0;
        }
        finally { navigatingUp = false; }
    }
    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (client == null) { SetStatus("请先连接服务端", "DangerBrush"); return; }
        var dialog = new OpenFileDialog { Multiselect = true, Title = "上传文件到服务端当前目录" };
        if (dialog.ShowDialog() != true) return;
        var endpoint = Endpoint; string targetDirectory = directory;
        await ExecuteAsync(async ct =>
        {
            BusyText.Text = "正在上传…";
            ShowProgress("准备上传");
            int uploaded = await fileOperations.UploadFilesAsync(endpoint, dialog.FileNames, targetDirectory,
                name => entries.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)),
                name => Dialog.Confirm(Window.GetWindow(this), $"服务端已存在 {name}，是否覆盖？", "上传覆盖"),
                (name, value) =>
                {
                    if (value is null) ShowProgress(name);
                    else SetProgress(value.Value, $"{name} {value:F1}%");
                }, ct);
            navigation.InvalidateCache();
            HideProgress();
            await NavigateAsync(targetDirectory, false, ct);
            SetStatus(uploaded > 0 ? "上传完成" : "未上传文件", uploaded > 0 ? "SuccessBrush" : "MutedBrush");
            if (uploaded > 0) Toast.Show(Window.GetWindow(this), $"已上传 {uploaded} 个文件");
        }, cancellable: true);
    }
    private void Grid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        bool blocked = FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(source) is not null
            || FindAncestor<System.Windows.Controls.Primitives.DataGridColumnHeader>(source) is not null;
        var row = ItemsControl.ContainerFromElement(FileGrid, source) as DataGridRow;
        bool control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        dragArmed = !IsBusy && !blocked && control && e.ClickCount < 2 && row?.Item is RemoteEntry;
        // Ctrl 点击已选中的行会被 DataGrid 切换为未选中，拖动时保留按下前的选择。
        dragSelection = dragArmed && row?.IsSelected == true ? FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray() : null;
        dragOrigin = e.GetPosition(FileGrid);
        Log.Debug("拖拽准备；行内 {OnRow}，Ctrl {Control}，允许 {Armed}，选中 {Count}",
            row is not null, control, dragArmed, FileGrid.SelectedItems.Count);
    }
    private void Grid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        dragArmed = false;
        dragSelection = null;
        if (dragInProgress) e.Handled = true;
    }
    private async void Grid_MouseMove(object sender, MouseEventArgs e)
    {
        if (dragInProgress) { e.Handled = true; return; }
        if (!dragArmed || busy || client is null) return;
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            dragArmed = false;
            dragSelection = null;
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed) return;
        Point current = e.GetPosition(FileGrid);
        if (Math.Abs(current.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragArmed = false;
        var selected = dragSelection ?? FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray();
        dragSelection = null;
        if (selected.Length == 0) return;
        if (FileGrid.SelectionMode == DataGridSelectionMode.Single) FileGrid.SelectedItem = selected[0];
        else
            foreach (var entry in selected)
                if (!FileGrid.SelectedItems.Contains(entry)) FileGrid.SelectedItems.Add(entry);
        e.Handled = true;
        var endpoint = Endpoint;
        bool copyToClipboard = IsElevated();
        bool copyOnRelease = false;
        dragInProgress = true;
        UpdateAnnotateButton();
        try
        {
            using var preview = new RemoteDragPreview(endpoint, selected, Window.GetWindow(this), copyToClipboard);
            preview.Show();
            if (copyToClipboard) copyOnRelease = await preview.WaitForReleaseAsync();
            else
            {
                Log.Information("开始拖出远程文件；数量 {Count}", selected.Length);
                RemoteFileDataObject.Start(endpoint, selected, preview.UpdatePosition);
            }
        }
        catch (Exception ex) { Log.Error(ex, "发起远程文件拖拽异常"); }
        finally
        {
            dragInProgress = false;
            FileGrid.ReleaseMouseCapture();
            UpdateAnnotateButton();
        }
        if (copyOnRelease && IsLoaded && ReferenceEquals(client, endpoint)) await CopyToClipboardAsync(selected);
    }
    private static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) { Log.Debug(ex, "检查管理员权限失败"); return false; }
    }
    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match) return match;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
    private void Grid_DragOver(object sender, DragEventArgs e)
    {
        bool accept = client != null && !busy && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void Grid_Drop(object sender, DragEventArgs e)
    {
        if (busy || client is null) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        e.Handled = true;
        var endpoint = Endpoint;
        string targetDirectory = directory;
        await ExecuteAsync(async ct =>
        {
            BusyText.Text = paths.Length == 1 ? "正在上传拖入的内容…" : $"正在上传 {paths.Length} 项…";
            ShowProgress(BusyText.Text);
            await fileOperations.UploadPathsAsync(endpoint, paths, targetDirectory,
                name => Dialog.Confirm(Window.GetWindow(this), $"服务端已存在 {name}，是否覆盖？", "拖入上传"),
                name => ShowProgress($"正在上传 {name}…"), (value, text) => SetProgress(value, text), ct);
            navigation.InvalidateCache();
            HideProgress();
            await NavigateAsync(targetDirectory, false, ct);
            SetStatus($"已拖入 {paths.Length} 项", "SuccessBrush");
            Toast.Show(Window.GetWindow(this), $"已拖入 {paths.Length} 项");
        }, cancellable: true);
    }
    private void Row_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row) return;
        // 与资源管理器一致：右键已选中的行保留多选，右键未选中的行改为只选该行。
        if (!row.IsSelected) FileGrid.SelectedItem = row.Item;
        row.Focus();
    }
    private void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not DataGridRow { Item: RemoteEntry entry } row) return;
        row.ContextMenu = BuildMenu(entry, showCopyShortcut: true);
        if (row.ContextMenu == null) e.Handled = true;
    }
    private ContextMenu BuildMenu(RemoteEntry entry, bool showCopyShortcut = false) =>
        BrowserMenuHelper.BuildContextMenu(
            this,
            entry,
            showCopyShortcut,
            async () =>
            {
                var selected = FileGrid.SelectedItems.Cast<RemoteEntry>().ToArray();
                await CopyToClipboardAsync(selected.Contains(entry) ? selected : [entry]);
            },
            IsAnnotatableEntry(entry),
            () => CanOpenAnnotation,
            () => OpenAnnotationAsync(entry),
            async () =>
            {
                if (busy || client == null) return;
                Log.Information("请求确认删除服务端文件；路径 {RemotePath}", entry.Path);
                if (!Dialog.ConfirmDanger(Window.GetWindow(this), $"确定永久删除服务端文件？\n\n{entry.Path}\n\n此操作会删除服务端磁盘上的文件，无法通过本程序恢复。", "删除服务端文件"))
                { Log.Information("用户取消删除服务端文件；路径 {RemotePath}", entry.Path); return; }
                await DeleteEntryAsync(entry);
            });
    private IProgress<RemoteTransferProgress> ArchiveProgress() => new Progress<RemoteTransferProgress>(value =>
    {
        bool indeterminate = value.Stage is "扫描目录" or "等待压缩";
        SetProgress(value.Percent, $"{value.Stage} {value.Percent:F1}%", indeterminate);
        SetStatus($"{value.Stage}：{value.Path}", "MutedBrush");
    });
    public Task AddArchiveAsync(RemoteEntry entry) => ExecuteAsync(async ct =>
    {
        BusyText.Text = "正在压缩…";
        SetProgress(0, "准备压缩");
        string archive = await fileOperations.CompressAsync(Endpoint, entry, ArchiveProgress(), ct);
        // 刷新 ZIP 所在目录，根目录压缩的结果放在根目录内。
        string parent = ParentPath(entry.Path);
        navigation.InvalidateCache();
        await NavigateAsync(parent, parent.Length == 0, ct);
        SetProgress(100, "压缩完成");
        SetStatus("压缩完成：" + archive, "SuccessBrush");
    }, cancellable: true);
    // 界面菜单确认后调用；公开方法便于同一界面流程的自动化验证。
    public Task DeleteEntryAsync(RemoteEntry entry) => ExecuteAsync(async () =>
    {
        await fileOperations.DeleteAsync(Endpoint, entry, CancellationToken.None);
        string parent = ParentPath(entry.Path);
        navigation.InvalidateCache();
        await NavigateAsync(parent, parent.Length == 0);
        SetStatus("已删除：" + entry.Path, "SuccessBrush");
    });
    public Task DownloadEntryAsync(RemoteEntry entry, string destination) => ExecuteAsync(async ct =>
    {
        BusyText.Text = "正在下载…";
        var endpoint = Endpoint; var progress = ArchiveProgress(); SetProgress(0, "准备下载");
        await fileOperations.DownloadAsync(endpoint, entry, destination, progress, ct);
        if (entry.IsDirectory) { navigation.InvalidateCache(); await NavigateAsync(ParentPath(entry.Path), ParentPath(entry.Path).Length == 0, ct); }
        SetProgress(100, "下载完成");
        SetStatus("下载完成，SHA-256 校验通过", "SuccessBrush");
    }, cancellable: true);
    private readonly ClipboardTransferService clipboardTransfer = new();
    private readonly RemoteFileOperationService fileOperations = new();
    // 准备文件后由 UI 线程写入系统剪贴板。
    public Task CopyToClipboardAsync(RemoteEntry entry) => CopyToClipboardAsync([entry]);
    public Task CopyToClipboardAsync(IReadOnlyList<RemoteEntry> selected) => ExecuteAsync(async ct =>
    {
        if (selected.Count == 0) return;
        BusyText.Text = selected.Count == 1
            ? (selected[0].IsDirectory ? "正在准备复制文件夹…" : "正在准备复制文件…")
            : $"正在准备复制 {selected.Count} 项…";
        ShowProgress(BusyText.Text);
        var paths = await clipboardTransfer.PrepareAsync(Endpoint, selected, (value, text) => SetProgress(value, text), ct);
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths);
        Clipboard.SetDataObject(data, true);
        SetStatus(selected.Count == 1 ? $"已复制 {selected[0].Name}，可在本地文件夹粘贴" : $"已复制 {selected.Count} 项，可在本地文件夹粘贴", "SuccessBrush");
        Toast.Show(Window.GetWindow(this), selected.Count == 1 ? $"已复制 {selected[0].Name}" : $"已复制 {selected.Count} 项");
    }, cancellable: true);
    private Task ExecuteAsync(Func<Task> action) => ExecuteAsync(_ => action(), false);
    private async Task ExecuteAsync(Func<CancellationToken, Task> action, bool cancellable = false)
    {
        if (IsBusy) return;
        using var operation = operations.TryBegin();
        if (operation is null) return;
        UpdateFileCommands();
        dragArmed = false;
        dragSelection = null;
        UpdateAnnotateButton();
        FileGrid.IsEnabled = false; FolderTree.IsEnabled = false; FilterHost.IsEnabled = false; FilterRightHost.IsEnabled = false; NavHost.IsEnabled = false;
        ShowBusy("正在处理…");
        CancelButton.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsEnabled = true;
        try { await action(operation.Token); }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested)
        {
            Log.Information("用户取消远程浏览器操作；当前目录 {RemoteDirectory}", directory);
            SetStatus("已取消", "MutedBrush");
        }
        catch (Exception ex) { Log.Error(ex, "远程浏览器操作失败；当前目录 {RemoteDirectory}", directory); SetStatus(ex.Message, "DangerBrush"); }
        finally
        {
            if (StatusText.Text == BusyText.Text) SetStatus("就绪");
            UploadProgress.IsIndeterminate = false;
            HideProgress();
            HideBusy();
            CancelButton.Visibility = Visibility.Collapsed;
            operation.Dispose();
            UpdateFileCommands();
            FileGrid.IsEnabled = true; FolderTree.IsEnabled = true; FilterHost.IsEnabled = true; FilterRightHost.IsEnabled = true; NavHost.IsEnabled = true;
            UpdateAnnotateButton();
        }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!operations.IsBusy) return;
        CancelButton.IsEnabled = false;
        SetStatus("正在取消…", "WarningBrush");
        operations.Cancel();
    }
    private void SetStatus(string text, string brushKey = "MutedBrush", Range? highlight = null)
    {
        ApplyStatusText(StatusText, text, highlight);
        BrowserStatusDot.Fill = ThemeBrush(brushKey);
        StatusChanged?.Invoke(text, brushKey, highlight);
    }
    internal static void ApplyStatusText(TextBlock target, string text, Range? highlight)
    {
        target.ToolTip = text;
        if (highlight is not { } range)
        {
            target.Text = text;
            return;
        }
        var emphasis = new System.Windows.Documents.Run(text[range]) { FontWeight = FontWeights.SemiBold };
        emphasis.SetResourceReference(System.Windows.Documents.Run.ForegroundProperty, "AccentBrush");
        target.Inlines.Clear();
        target.Inlines.Add(new System.Windows.Documents.Run(text[..range.Start]));
        target.Inlines.Add(emphasis);
        target.Inlines.Add(new System.Windows.Documents.Run(text[range.End..]));
    }
    private void ShowBusy(string text)
    {
        StartBusyIndicator(text);
        SetStatus(text);
    }
    private void StartBusyIndicator(string text)
    {
        BusyProgress.IsIndeterminate = true;
        BusyProgress.Value = 0;
        BusyText.Text = text;
        busyIndicatorTimer.Start();
    }
    private void DisplayBusyIndicator()
    {
        busyIndicatorTimer.Stop();
        BusyIndicator.Visibility = Visibility.Visible;
    }
    private void HideBusy()
    {
        busyIndicatorTimer.Stop();
        BusyIndicator.Visibility = Visibility.Collapsed;
        BusyProgress.IsIndeterminate = true;
        BusyProgress.Value = 0;
    }
    private void ShowProgress(string text)
    {
        SetProgress(0, text, indeterminate: true);
    }
    private void SetProgress(double value, string text, bool indeterminate = false)
    {
        UploadProgress.IsIndeterminate = indeterminate;
        value = Math.Clamp(value, 0, 100);
        if (!indeterminate) UploadProgress.Value = value;
        UploadText.Text = text;
        UploadText.ToolTip = text;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressChanged?.Invoke(text, value, indeterminate, true);
    }
    private void HideProgress()
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        UploadText.Text = "";
        ProgressChanged?.Invoke("", 0, false, false);
    }
    private Brush ThemeBrush(string key) => (Brush)FindResource(key);
}

public sealed class FileIconConverter : IValueConverter
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RemoteEntry entry) return null;
        return GetIcon(entry);
    }

    public static ImageSource? GetIcon(RemoteEntry entry, bool large = false)
    {
        string extension = entry.IsDirectory ? "<folder>" : Path.GetExtension(entry.Name);
        string key = extension + (large ? ":large" : ":small");
        if (Cache.TryGetValue(key, out var cached)) return cached;
        string path = entry.IsDirectory ? "folder" : "file" + extension;
        const uint useAttributes = 0x10, icon = 0x100, smallIcon = 0x1;
        uint flags = useAttributes | icon | (large ? 0x4000u /* SYSICONINDEX */ : smallIcon);
        if (SHGetFileInfo(path, entry.IsDirectory ? 0x10u : 0x80u, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(), flags) == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
        try
        {
            if (large)
            {
                IShellImageList? list = null;
                try
                {
                    var iid = typeof(IShellImageList).GUID;
                    if (SHGetImageList(4 /* SHIL_JUMBO */, ref iid, out list) >= 0
                        && list.GetIcon(info.IconIndex, 1, out var jumbo) >= 0 && jumbo != IntPtr.Zero)
                    {
                        DestroyIcon(info.Icon);
                        info.Icon = jumbo;
                    }
                }
                catch (Exception ex) { Log.Debug(ex, "读取大文件图标失败；扩展名 {Extension}", extension); }
                finally { if (list is not null) Marshal.ReleaseComObject(list); }
            }
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze(); Cache[key] = image; return image;
        }
        finally { DestroyIcon(info.Icon); }
    }
    [DllImport("shell32.dll")] private static extern int SHGetImageList(int size, ref Guid iid, out IShellImageList list);
    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellImageList
    {
        [PreserveSig] int Add(IntPtr image, IntPtr mask, out int index);
        [PreserveSig] int ReplaceIcon(int index, IntPtr icon, out int result);
        [PreserveSig] int SetOverlayImage(int image, int overlay);
        [PreserveSig] int Replace(int index, IntPtr image, IntPtr mask);
        [PreserveSig] int AddMasked(IntPtr image, uint mask, out int index);
        [PreserveSig] int Draw(IntPtr parameters);
        [PreserveSig] int Remove(int index);
        [PreserveSig] int GetIcon(int index, uint flags, out IntPtr icon);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class FileKindConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RemoteEntry entry) return "";
        if (entry.IsDirectory) return "文件夹";
        return entry.Kind switch
        {
            ".txt" => "文本",
            ".log" => "日志",
            ".json" => "JSON",
            ".jpg" or ".png" => "图片",
            ".exe" => "程序",
            ".zip" => "ZIP",
            ".dll" => "DLL",
            _ => string.IsNullOrEmpty(entry.Kind) ? "文件" : entry.Kind.TrimStart('.').ToUpperInvariant()
        };
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class FileSizeConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RemoteEntry entry || entry.IsDirectory) return "";
        double bytes = entry.Length;
        if (bytes < 1024) return $"{bytes:N0} B";
        if (bytes < 1024d * 1024) return $"{bytes / 1024d:N1} KB";
        if (bytes < 1024d * 1024 * 1024) return $"{bytes / (1024d * 1024):N1} MB";
        return $"{bytes / (1024d * 1024 * 1024):N1} GB";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public enum ToastKind { Info, Success, Warning, Danger }

/// <summary>�������½ǵ�������ʾ�����ı����в��֡�</summary>
public static class Toast
{
    public static void Show(Window? owner, string message, ToastKind kind = ToastKind.Success, int milliseconds = 2200)
    {
        if (owner?.Content is not Visual visual) return;
        var layer = AdornerLayer.GetAdornerLayer(visual);
        if (layer is null) return;
        Color color = kind switch
        {
            ToastKind.Success => Color.FromRgb(0x4C, 0xC3, 0x8A),
            ToastKind.Warning => Color.FromRgb(0xE5, 0xB5, 0x67),
            ToastKind.Danger => Color.FromRgb(0xE0, 0x6C, 0x75),
            _ => Color.FromRgb(0x8A, 0xB4, 0xF8)
        };
        var content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x20, 0x21, 0x24)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 7, 14, 7),
            Opacity = 0,
            Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.16, Color = Colors.Black },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(color), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = message, Foreground = Brushes.White, FontSize = 12, MaxWidth = 440, TextTrimming = TextTrimming.CharacterEllipsis }
                }
            }
        };
        var adorner = new ToastAdorner(visual as UIElement ?? owner, content);
        layer.Add(adorner);
        content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!owner.IsVisible)
            {
                try { layer.Remove(adorner); } catch (Exception ex) { Log.Debug(ex, "移除窗口关闭后的提示失败"); }
                return;
            }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) =>
            {
                try { layer.Remove(adorner); } catch (Exception ex) { Log.Debug(ex, "移除提示失败"); }
                content.BeginAnimation(UIElement.OpacityProperty, null);
            };
            content.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }

    private sealed class ToastAdorner : Adorner
    {
        private readonly UIElement child;
        public ToastAdorner(UIElement adorned, UIElement child) : base(adorned)
        {
            this.child = child;
            AddVisualChild(child);
        }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => child;
        protected override Size MeasureOverride(Size constraint)
        {
            child.Measure(constraint);
            // 覆盖整个被装饰元素，才能把提示定位到右下角。
            return AdornedElement.RenderSize;
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            child.Measure(finalSize);
            var size = child.DesiredSize;
            child.Arrange(new Rect(
                Math.Max(0, finalSize.Width - size.Width - 20),
                Math.Max(0, finalSize.Height - size.Height - 20),
                size.Width, size.Height));
            return finalSize;
        }
    }
}
