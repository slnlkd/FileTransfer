using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RemoteFiles.Desktop;
using WpfPath = System.Windows.Shapes.Path;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

public partial class MainWindow
{
    private const double MaxTabWidth = 144;
    private const double MinTabWidth = 120;
    private readonly List<ServerTab> tabs = [];
    private readonly Dictionary<string, ServerTab> tabsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim settingsSaveGate = new(1, 1);
    private readonly List<(ListBoxItem Item, WpfPath Check)> chooserChecks = [];
    private ServerTab? activeTab;
    private bool sidebarVisible = true;
    private bool syncingChooser;
    private int chooserVersion;
    private bool windowCloseConfirmed;
    private bool closingInProgress;
    private ServerTab? ActiveOnlineTab => activeTab is { Online: true } tab && tab.Session.Client is not null ? tab : null;

    private static string EndpointKey(string host, int port) =>
        $"{host.Trim().Trim('[', ']').ToLowerInvariant()}|{port}";

    private void InitializeServerTabs()
    {
        // 扩大滚动裁区，反向圆角留在视口内。标签、侧栏按钮和加号的位置保持不变。
        const double r = ServerTabView.FootRadius;
        ServerTabs.Margin = new Thickness(r, 0, r, 0);
        TabScroll.Margin = new Thickness(-r, 0, -r, 0);
        EndpointBox.TextChanged += (_, _) =>
        {
            ClearConnectionError();
            if (ServerChooserPopup.IsOpen) SyncChooserSelection();
        };
        ServerChooserPopup.Placement = PlacementMode.Custom;
        ServerChooserPopup.CustomPopupPlacementCallback = PlaceServerChooser;
        EmptyGuide.Visibility = Visibility.Visible;
        EmptyActionsSlot.Child = WindowActions;
        ArrangeActions();
    }

    private static CustomPopupPlacement[] PlaceServerChooser(Size popupSize, Size targetSize, Point offset) =>
    [
        new(new Point(0, targetSize.Height + 1), PopupPrimaryAxis.Vertical),
        new(new Point(-(popupSize.Width - targetSize.Width), targetSize.Height + 1), PopupPrimaryAxis.Horizontal)
    ];

    private void AddServerTab_Click(object sender, RoutedEventArgs e)
    {
        if (ServerChooserPopup.IsOpen) { CloseServerChooser(false); return; }
        OpenServerChooser();
    }

    private void OpenServerChooser()
    {
        int version = ++chooserVersion;
        ClearConnectionError();
        RefreshChooserList();
        ServerChooserPopup.PlacementTarget = AddServerTabButton;
        ServerChooserPopup.IsOpen = true;
        string initialText = EndpointBox.Text;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (version != chooserVersion || !ServerChooserPopup.IsOpen || EndpointBox.Text != initialText ||
                ServerChooserSurface.IsKeyboardFocusWithin) return;
            if (ServerChooserList.SelectedItem is ListBoxItem selected) selected.Focus();
            else EndpointBox.Focus();
        }), DispatcherPriority.Input);
    }

    private void CloseServerChooser(bool focusAddButton)
    {
        if (!ServerChooserPopup.IsOpen) return;
        ServerChooserPopup.IsOpen = false;
        if (!focusAddButton) return;
        int version = chooserVersion;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (version == chooserVersion && !ServerChooserPopup.IsOpen) AddServerTabButton.Focus();
        }), DispatcherPriority.Input);
    }

    private void RefreshChooserList()
    {
        chooserChecks.Clear();
        ServerChooserList.Items.Clear();
        var addresses = recentEndpoints.Concat(EndpointSettingsService.PresetEndpoints)
            .Concat(tabs.Select(tab => tab.Address))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string address in addresses)
        {
            if (!EndpointSettingsService.TryParseEndpoint(address, out string host, out int port)) continue;
            string normalizedHost = EndpointSettingsService.ResolvePresetHost(host);
            string key = EndpointKey(normalizedHost, port);
            tabsByKey.TryGetValue(key, out var open);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Image
            {
                Source = FindResource("FilesServerImage") as ImageSource,
                Width = 16, Height = 16, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
            };
            var text = new TextBlock
            {
                Text = address, VerticalAlignment = VerticalAlignment.Center, FontSize = (double)FindResource("FilesBodySize"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };
            if (open is not null)
            {
                var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, open.Status switch
                {
                    ServerTabStatus.Online => "SuccessBrush",
                    ServerTabStatus.Connecting => "AnnotationActionBrush",
                    ServerTabStatus.Failed => "DangerBrush",
                    _ => "MutedBrush"
                });
                var openText = new TextBlock { Text = "已打开", FontSize = 12, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                openText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                right.Children.Add(dot);
                right.Children.Add(openText);
            }
            var check = new WpfPath
            {
                Data = Geometry.Parse("M1.5,6 L5,9.5 L11,2.5"), Width = 12, Height = 12, Stretch = Stretch.Uniform,
                StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            check.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            right.Children.Add(check);
            Grid.SetColumn(icon, 0);
            Grid.SetColumn(text, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(icon);
            grid.Children.Add(text);
            grid.Children.Add(right);
            var item = new ListBoxItem { Content = grid, Tag = address, ToolTip = address };
            AutomationProperties.SetName(item, address + (open is not null ? "，已打开" : ""));
            ServerChooserList.Items.Add(item);
            chooserChecks.Add((item, check));
        }
        SyncChooserSelection();
    }

    private void SyncChooserSelection()
    {
        string draft = EndpointBox.Text.Trim();
        syncingChooser = true;
        try
        {
            ServerChooserList.SelectedItem = ServerChooserList.Items.OfType<ListBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Tag as string, draft, StringComparison.OrdinalIgnoreCase));
        }
        finally { syncingChooser = false; }
        UpdateChooserChecks();
    }

    private void UpdateChooserChecks()
    {
        foreach (var (item, check) in chooserChecks)
            check.Visibility = ReferenceEquals(ServerChooserList.SelectedItem, item) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ServerChooserList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncingChooser && ServerChooserList.SelectedItem is ListBoxItem { Tag: string address })
        {
            EndpointBox.Text = address;
            ClearConnectionError();
        }
        UpdateChooserChecks();
    }

    private void ServerChooserList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Connect_Click(ConnectButton, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseServerChooser(true);
        }
    }

    private void ClearConnectionError()
    {
        if (ConnectionErrorText is null) return;
        ConnectionErrorText.Text = "";
        ConnectionErrorText.Visibility = Visibility.Collapsed;
    }

    private void ShowConnectionError(string message)
    {
        ConnectionErrorText.Text = message;
        ConnectionErrorText.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (closed) return;
        if (!EndpointSettingsService.TryParseEndpoint(EndpointBox.Text, out string host, out int port))
        {
            const string error = "请输入地址和端口，端口范围为 1～65535，例如 10.100.40.181:9501。";
            ShowConnectionError(error);
            SetStatus(error, "WarningBrush");
            EndpointBox.Focus();
            return;
        }
        ClearConnectionError();
        CloseServerChooser(false);
        string normalizedHost = EndpointSettingsService.ResolvePresetHost(host);
        string address = EndpointSettingsService.FormatEndpoint(normalizedHost, port);
        string key = EndpointKey(normalizedHost, port);
        if (tabsByKey.TryGetValue(key, out var existing))
        {
            ActivateTab(existing);
            if (existing.Status is ServerTabStatus.Disconnected or ServerTabStatus.Failed)
                await ReconnectTabAsync(existing);
            else if (existing.Status == ServerTabStatus.Connecting)
                SetStatus($"正在连接 {existing.Address}…", "WarningBrush");
            return;
        }
        var session = createSession();
        var browser = new RemoteBrowser();
        browser.EnableFilesLayout();
        var view = new ServerTabView(this, address);
        var tab = new ServerTab
        {
            Host = normalizedHost, Port = port, Address = address,
            Session = session, Browser = browser, View = view
        };
        AttachTabEvents(tab);
        tabs.Add(tab);
        tabsByKey[key] = tab;
        PageHost.Children.Add(browser);
        browser.Visibility = Visibility.Collapsed;
        ServerTabs.Children.Add(view);
        UpdateTabLabelsAndStates();
        ActivateTab(tab);
        await ConnectTabAsync(tab);
    }

    private void AttachTabEvents(ServerTab tab)
    {
        tab.View.SelectRequested += (_, _) => ActivateTab(tab);
        tab.View.CloseRequested += async (_, _) => await CloseTabAsync(tab);
        tab.View.ReconnectRequested += async (_, _) => await ReconnectTabAsync(tab);
        tab.View.DisconnectRequested += async (_, _) => await DisconnectTabAsync(tab);
        tab.View.CopyAddressRequested += (_, _) => CopyTabAddress(tab);
        tab.View.CloseOthersRequested += async (_, _) => await CloseOtherTabsAsync(tab);
        tab.Browser.StatusChanged += (text, key, highlight) => OnTabStatus(tab, text, key, highlight);
        tab.Browser.ProgressChanged += (text, percent, indeterminate, visible) => OnTabProgress(tab, text, percent, indeterminate, visible);
        tab.Browser.SelectionCountChanged += (selected, total) => OnTabSelection(tab, selected, total);
    }

    private async Task ConnectTabAsync(ServerTab tab)
    {
        if (closed || !tabs.Contains(tab) || tab.Status == ServerTabStatus.Connecting) return;
        int generation = ++tab.Generation;
        CloseTabWindows(tab);
        if (ReferenceEquals(tab, activeTab))
        {
            updateCheck?.Cancel();
            updateCheck = null;
            pendingUpdate = null;
            UpdateBadge.Visibility = Visibility.Collapsed;
        }
        tab.Status = ServerTabStatus.Connecting;
        tab.Error = null;
        SetTabStatus(tab, "正在连接服务端…", "WarningBrush", null);
        UpdateTabVisual(tab);
        tab.Browser.IsEnabled = false;
        try
        {
            var client = tab.Session.BeginConnection(tab.Host, tab.Port);
            var token = tab.Session.ConnectionToken;
            Log.Information("远程文件客户端连接中；Host {Host}，Port {Port}", tab.Host, tab.Port);
            await tab.Browser.ConnectAsync(client, token);
            if (closed || !tabs.Contains(tab) || tab.Generation != generation || !ReferenceEquals(tab.Session.Client, client)) return;
            tab.Status = ServerTabStatus.Online;
            recentEndpoints = recentEndpoints.Prepend(tab.Address).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
            bool settingsSaved = true;
            try { await SaveEndpointSettingsAsync(tab.Host, tab.Port, recentEndpoints); }
            catch (Exception ex)
            {
                settingsSaved = false;
                Log.Warning(ex, "保存客户端配置失败；路径 {SettingsPath}", endpointSettings.Path);
            }
            if (closed || !tabs.Contains(tab) || tab.Generation != generation || !ReferenceEquals(tab.Session.Client, client)) return;
            UpdateTabVisual(tab);
            if (tab.Browser.ProtocolWarning is { } protocolWarning)
                SetTabStatus(tab, protocolWarning, "WarningBrush", null);
            else
                SetTabStatus(tab, settingsSaved ? "已连接" : "已连接，配置保存失败，下次需重新选择或输入。",
                    settingsSaved ? "SuccessBrush" : "WarningBrush", null);
            Log.Information("远程文件客户端连接成功；Host {Host}，Port {Port}", tab.Host, tab.Port);
            if (ReferenceEquals(tab, activeTab)) _ = CheckForUpdatesAsync(true);
        }
        catch (OperationCanceledException) when (closed || !tabs.Contains(tab) || tab.Generation != generation)
        {
        }
        catch (Exception ex)
        {
            if (closed || !tabs.Contains(tab) || tab.Generation != generation) return;
            Log.Error(ex, "远程文件客户端连接失败");
            tab.Browser.Disconnect();
            tab.Session.Disconnect();
            tab.Status = ServerTabStatus.Failed;
            tab.Error = ex.Message;
            UpdateTabVisual(tab);
            SetTabStatus(tab, "连接失败：" + ex.Message, "DangerBrush", null);
        }
        finally
        {
            if (!closed && tabs.Contains(tab)) tab.Browser.IsEnabled = true;
            if (!closed && tabs.Contains(tab) && tab.Generation == generation)
            {
                UpdateTabVisual(tab);
                if (ReferenceEquals(tab, activeTab)) SyncFooter(tab);
            }
        }
    }

    private async Task SaveEndpointSettingsAsync(string host, int port, string[] recent)
    {
        await settingsSaveGate.WaitAsync();
        try { await endpointSettings.SaveAsync(host, port, recent); }
        finally { settingsSaveGate.Release(); }
    }

    private async Task ReconnectTabAsync(ServerTab tab)
    {
        if (closed || !tabs.Contains(tab) || tab.Status == ServerTabStatus.Connecting) return;
        if (!await PreparePageAsync(tab, "重新连接")) return;
        if (!tabs.Contains(tab)) return;
        ActivateTab(tab);
        await ConnectTabAsync(tab);
    }

    private async Task DisconnectTabAsync(ServerTab tab)
    {
        if (closed || !tabs.Contains(tab) || tab.Status != ServerTabStatus.Online) return;
        if (!await PreparePageAsync(tab, "断开连接")) return;
        if (!tabs.Contains(tab)) return;
        if (ReferenceEquals(tab, activeTab))
        {
            updateCheck?.Cancel();
            updateCheck = null;
            pendingUpdate = null;
            UpdateBadge.Visibility = Visibility.Collapsed;
        }
        tab.Generation++;
        tab.Session.Disconnect();
        tab.Browser.Disconnect();
        tab.Status = ServerTabStatus.Disconnected;
        tab.Error = null;
        UpdateTabVisual(tab);
        SetTabStatus(tab, "已断开连接", "MutedBrush", null);
        if (ServerChooserPopup.IsOpen) RefreshChooserList();
    }

    private void CopyTabAddress(ServerTab tab)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.SetText(tab.Address);
                SetStatus("已复制服务器地址", "SuccessBrush");
                return;
            }
            catch (ExternalException ex) when (attempt < 2)
            {
                Thread.Sleep(30);
                Log.Debug(ex, "复制服务器地址暂时失败，重试 {Attempt}", attempt + 1);
            }
            catch (ExternalException ex)
            {
                Log.Warning(ex, "复制服务器地址失败");
                SetStatus("无法访问剪贴板，请重试", "WarningBrush");
                return;
            }
        }
    }

    private async Task CloseOtherTabsAsync(ServerTab keep)
    {
        if (!tabs.Contains(keep)) return;
        foreach (var other in tabs.Where(tab => !ReferenceEquals(tab, keep)).ToArray())
            if (!await CloseTabAsync(other)) return;
        if (tabs.Contains(keep)) ActivateTab(keep);
    }

    private async Task<bool> CloseTabAsync(ServerTab tab)
    {
        if (!tabs.Contains(tab)) return true;
        if (!await PreparePageAsync(tab, "关闭标签")) return false;
        if (!tabs.Contains(tab)) return true;
        int index = tabs.IndexOf(tab);
        bool wasActive = ReferenceEquals(activeTab, tab);
        if (wasActive)
        {
            tab.Browser.DetachSharedChrome();
            tab.Browser.IsForegroundPage = false;
            tab.Browser.Visibility = Visibility.Collapsed;
            if (ReferenceEquals(FindName("Browser"), tab.Browser)) UnregisterName("Browser");
            activeTab = null;
        }
        tabs.RemoveAt(index);
        tabsByKey.Remove(EndpointKey(tab.Host, tab.Port));
        PageHost.Children.Remove(tab.Browser);
        ServerTabs.Children.Remove(tab.View);
        tab.Browser.IsForegroundPage = false;
        tab.Browser.ClosePage();
        tab.Session.Dispose();
        UpdateTabLabelsAndStates();
        ArrangeTabs();
        if (wasActive)
        {
            if (tabs.Count > 0) ActivateTab(tabs[Math.Min(index, tabs.Count - 1)]);
            else ShowEmptyClientGuide();
        }
        if (ServerChooserPopup.IsOpen) RefreshChooserList();
        return true;
    }

    private async Task<bool> PreparePageAsync(ServerTab tab, string action)
    {
        if (!tabs.Contains(tab)) return true;
        await tab.Browser.WaitForAnnotationWritesAsync();
        if (!tab.Browser.CloseAnnotationWindow()) return false;
        if (!tab.Browser.CloseSecondaryViewers()) return false;
        if (tab.Browser.HasActiveOperation)
        {
            if (!Dialog.Confirm(this, $"服务器 {tab.Address} 仍有操作进行中，{action}将取消该操作。是否继续？", "未完成的操作"))
                return false;
            tab.Browser.CancelActiveOperation();
            while (tab.Browser.HasActiveOperation) await Task.Delay(20);
        }
        CloseTabWindows(tab);
        return true;
    }

    private void CloseTabWindows(ServerTab tab)
    {
        if (tab.ReportWindow is { } report)
        {
            report.Close();
            if (ReferenceEquals(tab.ReportWindow, report)) tab.ReportWindow = null;
        }
        if (tab.ExportWindow is { } export)
        {
            export.Close();
            if (ReferenceEquals(tab.ExportWindow, export)) tab.ExportWindow = null;
        }
    }

    private void ActivateTab(ServerTab tab)
    {
        if (!tabs.Contains(tab)) return;
        if (ReferenceEquals(activeTab, tab))
        {
            UpdateTabLabelsAndStates();
            SyncFooter(tab);
            return;
        }
        if (activeTab is { } old)
        {
            old.Browser.IsForegroundPage = false;
            old.Browser.DetachSharedChrome();
            old.Browser.Visibility = Visibility.Collapsed;
        }
        if (FindName("Browser") is not null) UnregisterName("Browser");
        if (ReferenceEquals(EmptyActionsSlot.Child, WindowActions)) EmptyActionsSlot.Child = null;
        activeTab = tab;
        ArrangeTabs();
        EmptyGuide.Visibility = Visibility.Collapsed;
        tab.Browser.Visibility = Visibility.Visible;
        tab.Browser.IsForegroundPage = true;
        tab.Browser.SetSidebarVisible(sidebarVisible);
        tab.Browser.AttachSharedChrome(WindowActions, StatusSurface);
        ArrangeActions();
        RegisterName("Browser", tab.Browser);
        UpdateTabLabelsAndStates();
        SyncFooter(tab);
        UpdateWindowTitle();
        updateCheck?.Cancel();
        updateCheck = null;
        pendingUpdate = null;
        UpdateBadge.Visibility = Visibility.Collapsed;
        if (tab.Online) _ = CheckForUpdatesAsync(true);
    }

    private void ShowEmptyClientGuide()
    {
        activeTab = null;
        EmptyGuide.Visibility = Visibility.Visible;
        ArrangeActions();
        if (!ReferenceEquals(EmptyActionsSlot.Child, WindowActions)) EmptyActionsSlot.Child = WindowActions;
        UpdateWindowTitle();
        updateCheck?.Cancel();
        updateCheck = null;
        pendingUpdate = null;
        UpdateBadge.Visibility = Visibility.Collapsed;
    }

    private void UpdateWindowTitle()
    {
        string version = updateService.CurrentVersion.ToString(3);
        Title = activeTab is null
            ? $"远程文件管理 · 客户端 v{version}"
            : $"{activeTab.Address} · 远程文件管理 · 客户端 v{version}";
    }

    private void UpdateTabLabelsAndStates()
    {
        // IPv4 优先显示尾号。同尾号展开主机，同主机的多个连接再补端口。
        static string Label(ServerTab tab) =>
            System.Net.IPAddress.TryParse(tab.Host, out var ip) &&
            ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                ? ip.GetAddressBytes()[3].ToString()
                : tab.Host;

        foreach (var group in tabs.GroupBy(Label, StringComparer.OrdinalIgnoreCase))
        {
            bool unique = group.Count() == 1;
            foreach (var host in group.GroupBy(tab => tab.Host, StringComparer.OrdinalIgnoreCase))
            {
                bool showPort = host.Count() > 1;
                foreach (var tab in host)
                {
                    tab.ShortName = unique ? group.Key : showPort ? tab.Address : tab.Host;
                    UpdateTabVisual(tab);
                }
            }
        }
        EmptyGuide.Visibility = tabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateWindowTitle();
    }

    private void UpdateTabVisual(ServerTab tab)
    {
        int index = tabs.IndexOf(tab);
        bool showSeparator = !ReferenceEquals(tab, activeTab) && index > 0
            && !ReferenceEquals(tabs[index - 1], activeTab);
        tab.View.Update(tab.ShortName, tab.Address, tab.Status, ReferenceEquals(tab, activeTab), showSeparator, tabs.Count > 1);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key == Key.T)
        {
            e.Handled = true;
            OpenServerChooser();
            return;
        }
        if (ctrl && e.Key == Key.W)
        {
            if (activeTab is null) return;
            e.Handled = true;
            _ = CloseTabAsync(activeTab);
            return;
        }
        if (ctrl && e.Key == Key.Tab && tabs.Count > 1)
        {
            e.Handled = true;
            int index = activeTab is null ? 0 : tabs.IndexOf(activeTab);
            int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
            ActivateTab(tabs[(index + step + tabs.Count) % tabs.Count]);
            return;
        }
        if (e.Key == Key.Escape && ServerChooserPopup.IsOpen)
        {
            e.Handled = true;
            CloseServerChooser(true);
        }
    }

    private void TabStripHost_SizeChanged(object sender, SizeChangedEventArgs e) => ArrangeTabs();

    private void ArrangeTabs()
    {
        double available = Math.Max(0, TitleBar.ActualWidth
            - SidebarToggle.ActualWidth - SidebarToggle.Margin.Left - SidebarToggle.Margin.Right
            - TitleSystemButtons.ActualWidth - AddServerTabButton.ActualWidth - AddServerTabButton.Margin.Left - 1);
        int count = tabs.Count;
        if (count == 0) { TabScroll.Width = 2 * ServerTabView.FootRadius; return; }
        double each = Math.Min(MaxTabWidth, Math.Floor(available / count));
        if (each < MinTabWidth) each = MinTabWidth;
        foreach (var tab in tabs)
            tab.View.Width = tab.ShortName.Length <= 3 ? each : Math.Clamp(88 + tab.ShortName.Length * 7, MaxTabWidth, 360);
        double total = tabs.Sum(tab => tab.View.Width);
        double viewport = Math.Min(total, available);
        TabScroll.Width = viewport + 2 * ServerTabView.FootRadius;
        if (activeTab is not null)
        {
            int index = tabs.IndexOf(activeTab);
            double tabLeft = tabs.Take(index).Sum(tab => tab.View.Width);
            double tabRight = tabLeft + activeTab.View.Width;
            double offset = TabScroll.HorizontalOffset;
            if (tabLeft < offset) TabScroll.ScrollToHorizontalOffset(tabLeft);
            else if (viewport > 0 && tabRight > offset + viewport) TabScroll.ScrollToHorizontalOffset(tabRight - viewport);
        }
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (windowCloseConfirmed) return;
        bool needsAttention = tabs.Any(tab => tab.Browser.HasActiveOperation || tab.Browser.ViewerWindows.Count > 0);
        if (!needsAttention) return;
        e.Cancel = true;
        if (closingInProgress) return;
        closingInProgress = true;
        try
        {
            foreach (var tab in tabs.ToArray())
                if (tabs.Contains(tab) && !await PreparePageAsync(tab, "关闭窗口")) return;
            // 若查看器同步完成关闭确认，先退出当前 Closing 回调，避免重入 Close。
            await Task.Yield();
            if (!IsVisible) return;
            windowCloseConfirmed = true;
            Close();
        }
        finally { closingInProgress = false; }
    }

    private void DisposeServerTabs()
    {
        foreach (var tab in tabs.ToArray())
        {
            if (ReferenceEquals(tab, activeTab))
            {
                tab.Browser.DetachSharedChrome();
                if (ReferenceEquals(FindName("Browser"), tab.Browser)) UnregisterName("Browser");
            }
            tab.Browser.IsForegroundPage = false;
            CloseTabWindows(tab);
            tab.Browser.Disconnect();
            tab.Session.Dispose();
        }
        tabs.Clear();
        tabsByKey.Clear();
        activeTab = null;
    }

    private void Sidebar_Click(object sender, RoutedEventArgs e)
    {
        sidebarVisible = !sidebarVisible;
        activeTab?.Browser.SetSidebarVisible(sidebarVisible);
        ArrangeActions();
    }

    // 同一组命令随侧栏收放移动，避免多份入口和重复订阅。
    private void ArrangeActions()
    {
        bool docked = activeTab is not null && sidebarVisible;
        activeTab?.Browser.DockSidebarActions(null, null);
        WindowActions.Children.Remove(ReportActions);
        WindowActions.Children.Remove(UtilityActions);
        var style = (Style)FindResource(docked ? "FilesSidebarAction" : "WindowActionButton");
        SettingsPopup.IsOpen = false;
        SettingsButton.Style = style;
        UtilityActions.BorderThickness = docked ? new Thickness(0, 1, 0, 0) : new Thickness(0);
        UtilityActions.Padding = docked ? new Thickness(0, 3, 0, 0) : new Thickness(0);
        foreach (var button in ReportActions.Children.OfType<Button>())
        {
            button.Style = style;
            button.SetResourceReference(HeightProperty, docked ? "FilesTreeRowHeight" : "FilesCommandSize");
        }
        ReportActions.Orientation = docked ? Orientation.Vertical : Orientation.Horizontal;
        if (docked) activeTab!.Browser.DockSidebarActions(ReportActions, UtilityActions);
        else
        {
            if (activeTab is not null) WindowActions.Children.Add(ReportActions);
            WindowActions.Children.Add(UtilityActions);
        }
    }

    private void OnTabStatus(ServerTab tab, string text, string key, Range? highlight)
    {
        if (!tabs.Contains(tab)) return;
        tab.LastStatusText = text;
        tab.LastStatusBrush = key;
        tab.LastStatusHighlight = highlight;
        if (ReferenceEquals(tab, activeTab)) ApplyFooterStatus(tab);
    }

    private void OnTabProgress(ServerTab tab, string text, double percent, bool indeterminate, bool visible)
    {
        if (!tabs.Contains(tab)) return;
        tab.LastProgressText = text;
        tab.LastProgressPercent = percent;
        tab.LastProgressIndeterminate = indeterminate;
        tab.LastProgressVisible = visible;
        if (ReferenceEquals(tab, activeTab)) ApplyFooterProgress(tab);
    }

    private void OnTabSelection(ServerTab tab, int selected, int? total)
    {
        if (!tabs.Contains(tab)) return;
        tab.LastSelected = selected;
        tab.LastTotal = total;
        if (ReferenceEquals(tab, activeTab)) ApplyFooterSelection(tab);
    }

    private void SetTabStatus(ServerTab tab, string text, string dot, Range? highlight = null)
    {
        tab.LastStatusText = text;
        tab.LastStatusBrush = dot;
        tab.LastStatusHighlight = highlight;
        if (ReferenceEquals(tab, activeTab)) ApplyFooterStatus(tab);
    }

    private void SetStatus(string text, string dot, Range? highlight = null)
    {
        if (activeTab is not null)
        {
            SetTabStatus(activeTab, text, dot, highlight);
            return;
        }
        RemoteBrowser.ApplyStatusText(StatusText, text, highlight);
        StatusDot.SetResourceReference(Shape.FillProperty, dot);
    }

    private void SyncFooter(ServerTab tab)
    {
        ApplyFooterStatus(tab);
        ApplyFooterProgress(tab);
        ApplyFooterSelection(tab);
    }

    private void ApplyFooterStatus(ServerTab tab)
    {
        RemoteBrowser.ApplyStatusText(StatusText, tab.LastStatusText, tab.LastStatusHighlight);
        StatusDot.SetResourceReference(Shape.FillProperty, tab.LastStatusBrush);
    }

    private void ApplyFooterProgress(ServerTab tab)
    {
        BrowserProgressPanel.Visibility = tab.LastProgressVisible ? Visibility.Visible : Visibility.Collapsed;
        if (!tab.LastProgressVisible) return;
        BrowserProgressText.Text = tab.LastProgressText;
        BrowserProgressText.ToolTip = tab.LastProgressText;
        BrowserProgress.IsIndeterminate = tab.LastProgressIndeterminate;
        if (!tab.LastProgressIndeterminate) BrowserProgress.Value = Math.Clamp(tab.LastProgressPercent, 0, 100);
    }

    private void ApplyFooterSelection(ServerTab tab)
    {
        SelectionText.Text = tab.LastTotal is null ? "" : tab.LastSelected == 0
            ? $"{tab.LastTotal} 项" : $"已选择 {tab.LastSelected} 项 / 共 {tab.LastTotal} 项";
        SelectionText.ToolTip = SelectionText.Text;
    }
}
