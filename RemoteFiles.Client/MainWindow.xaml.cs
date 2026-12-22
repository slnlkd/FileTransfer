using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Serilog;
using Transfer.Core;
using Transfer.Core.Remote;
using Transfer.Desktop;
using RemoteFiles.Desktop;

namespace RemoteFiles.Client;
public partial class MainWindow : Window
{
    private readonly IEndpointSettingsService endpointSettings;
    private readonly Func<ClientSession> createSession;
    private readonly ClientSession? initialSession;
    private readonly IDisposable? ownedServices;
    private bool closed;
    private CancellationTokenSource? updateCheck;
    private string[] recentEndpoints = [];
    private readonly IClientUpdateService updateService;
    private readonly Func<RemoteFileClient, AnnotationReportViewModel> createReport;
    private RemoteUpdateInfo? pendingUpdate;
    private LogViewer? logViewer;
    // 连接期间每 10 秒静默探测一次服务端更新清单，发布后无需重连即可出现蓝色提示。
    private static readonly TimeSpan UpdatePollInterval = TimeSpan.FromSeconds(10);
    private readonly DispatcherTimer updateTimer = new() { Interval = UpdatePollInterval };
    public MainWindow() : this(AppLogging.GetSettingsPath("remote-client.json")) { }
    public MainWindow(string settingsPath) : this(ClientServices.Create(settingsPath)) { }
    private MainWindow(ClientServices services)
        : this(services.Endpoints, services.Updates, services.ReportModels, services.CreateSessionFactory())
    {
        ownedServices = services;
    }
    public MainWindow(IEndpointSettingsService endpointSettings, IClientUpdateService updateService, ClientSession session,
        Func<RemoteFileClient, AnnotationReportViewModel>? createReport = null)
        : this(endpointSettings, updateService, createReport ?? ClientServices.CreateReportModel, SingleSessionFactory(session))
    {
        initialSession = session;
    }
    private static Func<ClientSession> SingleSessionFactory(ClientSession first)
    {
        bool used = false;
        return () =>
        {
            if (!used) { used = true; return first; }
            return new ClientSession(new RemoteFileClientFactory());
        };
    }
    internal MainWindow(IEndpointSettingsService endpointSettings, IClientUpdateService updateService,
        Func<RemoteFileClient, AnnotationReportViewModel>? createReport, Func<ClientSession> createSession)
    {
        this.endpointSettings = endpointSettings;
        this.updateService = updateService;
        this.createReport = createReport ?? ClientServices.CreateReportModel;
        this.createSession = createSession;
        InitializeComponent();
        ThemeManager.ApplyFiles(this);
        Shell.Children.Remove(WindowActions);
        Shell.Children.Remove(StatusSurface);
        InitializeServerTabs();
        UpdateWindowTitle();
        ConfigureUpdatePublishing();
        UpdateThemeButton();
        WindowLayout.Attach(this, "remote-client");
        SetStatus("就绪", "MutedBrush");
        var (endpoint, recent) = endpointSettings.Load();
        recentEndpoints = recent;
        SetEndpointOptions(endpoint);
        updateTimer.Tick += UpdateTimer_Tick;
        Loaded += (_, _) => { if (!closed) updateTimer.Start(); };
        Closing += Window_Closing;
        Closed += Window_Closed;
    }
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int preference = DwmWindowCornerRound;
            DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref preference, sizeof(int));
        }
        catch (Exception ex) { Log.Debug(ex, "设置圆角窗口失败"); }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private async void UpdateTimer_Tick(object? sender, EventArgs e)
    {
        if (!closed && ActiveOnlineTab is not null && pendingUpdate is null) await CheckForUpdatesAsync(true);
    }
    private void Window_Closed(object? sender, EventArgs e)
    {
        closed = true;
        updateTimer.Stop();
        updateTimer.Tick -= UpdateTimer_Tick;
        updateCheck?.Cancel();
        DisposeServerTabs();
        initialSession?.Dispose();
        ownedServices?.Dispose();
        Log.Information("远程文件客户端窗口关闭，会话和更新轮询已释放");
    }
    private void SetEndpointOptions(string endpoint)
    {
        EndpointBox.Text = endpoint;
    }
    private void EndpointBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CloseServerChooser(true); e.Handled = true; return; }
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Connect_Click(ConnectButton, e);
    }
    private async void UpdateBadge_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        if (closed || pendingUpdate is null || ActiveOnlineTab is not { } tab || tab.Session.Client is not { } client) return;
        var token = tab.Session.ConnectionToken;
        // 点击时重新读一次服务端清单，确保下载的是当前最新版本（而不是上次检查时的旧版本）。
        try
        {
            var latest = await client.CheckUpdateAsync(token);
            if (closed || token.IsCancellationRequested || !tab.Online || !ReferenceEquals(tab.Session.Client, client)) return;
            var current = updateService.CurrentVersion;
            if (!ClientUpdateService.IsNewer(latest.Version, current))
            {
                pendingUpdate = null;
                UpdateBadge.Visibility = Visibility.Collapsed;
                Dialog.Notify(this, $"当前已是最新版本 v{current.ToString(3)}。", "检查更新");
                return;
            }
            pendingUpdate = latest;
            SetUpdateTooltip(latest);
            await PromptUpdateAsync(tab, latest);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (closed || token.IsCancellationRequested || !tab.Online || !ReferenceEquals(tab.Session.Client, client)) return;
            Log.Warning(ex, "点击更新时检查最新版本失败");
            Dialog.Notify(this, "检查更新失败：" + ex.Message, "检查更新", DialogTone.Warning);
        }
    }
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsPopup.IsOpen)
        {
            SettingsPopup.IsOpen = false;
            return;
        }
        UpdateThemeButton();
        SettingsPopup.Placement = activeTab is not null && sidebarVisible ? PlacementMode.Top : PlacementMode.Bottom;
        CheckUpdatesButton.IsEnabled = ActiveOnlineTab is not null && updateCheck is null;
        CheckUpdatesButton.ToolTip = ActiveOnlineTab is null ? "请先连接服务器" : updateCheck is null ? null : "正在检查更新";
        ToolTipService.SetShowOnDisabled(CheckUpdatesButton, true);
        SettingsPopup.IsOpen = true;
    }

    private void Settings_Opened(object sender, EventArgs e) => ThemeButton.Focus();

    private void Settings_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        SettingsPopup.IsOpen = false;
        SettingsButton.Focus();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        await CheckForUpdatesAsync(false);
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        Dialog.Notify(this, $"远程文件管理 · 客户端 v{updateService.CurrentVersion.ToString(3)}", "关于软件");
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        ThemeManager.Toggle();
        UpdateThemeButton();
    }
    private void UpdateThemeButton()
    {
        ThemeIcon.Data = (Geometry)FindResource(ThemeManager.IsDark ? "IconSunGeometry" : "IconMoonGeometry");
        string label = ThemeManager.IsDark ? "切换到日间模式" : "切换到夜间模式";
        ThemeButton.Tag = label;
        System.Windows.Automation.AutomationProperties.SetName(ThemeButton, label);
    }
    private async Task CheckForUpdatesAsync(bool silent)
    {
        if (closed || updateCheck is not null || ActiveOnlineTab is not { } tab || tab.Session.Client is not { } client) return;
        using var check = CancellationTokenSource.CreateLinkedTokenSource(tab.Session.ConnectionToken);
        updateCheck = check;
        try
        {
            var info = await client.CheckUpdateAsync(check.Token);
            if (closed || check.IsCancellationRequested || !tab.Online || !ReferenceEquals(tab.Session.Client, client)) return;
            var current = updateService.CurrentVersion;
            if (!ClientUpdateService.IsNewer(info.Version, current))
            {
                pendingUpdate = null; UpdateBadge.Visibility = Visibility.Collapsed;
                if (!silent) Dialog.Notify(this, $"当前已是最新版本 v{current.ToString(3)}。", "检查更新");
                return;
            }
            pendingUpdate = info;
            SetUpdateTooltip(info);
            UpdateBadge.Visibility = Visibility.Visible;
            Log.Information("发现客户端新版本；当前 {Current}，最新 {Latest}", current.ToString(3), info.Version);
            if (!silent) await PromptUpdateAsync(tab, info);
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (closed || check.IsCancellationRequested || !tab.Online || !ReferenceEquals(tab.Session.Client, client)) return;
            if (silent) Log.Debug(ex, "自动检查更新失败");
            else
            {
                Log.Warning(ex, "检查更新失败");
                Dialog.Notify(this, "检查更新失败：" + ex.Message, "检查更新", DialogTone.Warning);
            }
        }
        finally { if (ReferenceEquals(updateCheck, check)) updateCheck = null; }
    }
    private void SetUpdateTooltip(RemoteUpdateInfo info)
    {
        UpdateBadge.ToolTip = new ToolTip
        {
            Content = new TextBlock
            {
                Text = $"发现新版本 v{info.Version}，点击更新"
                    + (string.IsNullOrWhiteSpace(info.Notes) ? "" : "\n" + info.Notes),
                MaxWidth = 380,
                TextWrapping = TextWrapping.Wrap
            },
            PlacementTarget = UpdateBadge,
            Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (popup, target, _) =>
            [
                new(new Point(target.Width - popup.Width, target.Height + 4), PopupPrimaryAxis.Vertical),
                new(new Point(target.Width - popup.Width, -popup.Height - 4), PopupPrimaryAxis.Vertical)
            ]
        };
    }

    private bool installing;

    private bool CanInstall()
    {
        if (closed || installing || closingInProgress) return false;
        if (settingsSaveGate.CurrentCount > 0 && !tabs.Any(t => t.Status == ServerTabStatus.Connecting
                || t.Browser.HasActiveOperation || t.Browser.ViewerWindows.Count > 0)
            && OwnedWindows.Count == 0) return true;
        Dialog.Notify(this, "请先完成所有标签页的操作，关闭图片、标注及其他子窗口，再切换版本。", "切换版本");
        return false;
    }

    private async void Classic_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        if (!CanInstall()) return;
        var tab = ActiveOnlineTab;
        var client = tab?.Session.Client;
        var token = tab?.Session.ConnectionToken ?? CancellationToken.None;
        if (!Dialog.Confirm(this, $"从 v{updateService.CurrentVersion.ToString(3)} 切换到经典版 v{ClassicClientRelease.Version}？\n\n"
            + "仅更改本机客户端，保留连接配置。首次使用可能需要下载约 63 MB，完成后自动重启。\n"
            + "以后可通过「检查更新」重新升级到最新版。", "切换到经典版")) return;
        await InstallVersionAsync(client, null, token);
    }

    private async Task PromptUpdateAsync(ServerTab tab, RemoteUpdateInfo info)
    {
        if (!CanInstall() || tab.Session.Client is not { } client) return;
        var token = tab.Session.ConnectionToken;
        if (new UpdateConfirmationWindow(this, info, updateService.CurrentVersion).ShowDialog() != true) return;
        await InstallVersionAsync(client, info, token);
    }

    private async Task InstallVersionAsync(RemoteFileClient? client, RemoteUpdateInfo? info, CancellationToken token)
    {
        if (token.IsCancellationRequested || !CanInstall()) return;
        installing = true;
        IsEnabled = false;
        try
        {
            if (info is null) await updateService.RestoreClassicAsync(this, client, token);
            else await updateService.ApplyUpdateAsync(this, client!, info, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (closed || token.IsCancellationRequested) return;
            Log.Warning(ex, "切换客户端版本失败");
            IsEnabled = true;
            Dialog.Notify(this, (info is null ? "切换到经典版失败，请确认服务器支持 2.3.0 回退。\n" : "更新失败：")
                + ex.Message, "切换版本", DialogTone.Warning);
        }
        finally
        {
            installing = false;
            if (!closed) IsEnabled = true;
        }
    }
    private void AnnotationReport_Click(object sender, RoutedEventArgs e)
    {
        if (closed || ActiveOnlineTab is not { } tab || tab.Session.Client is not { } client)
        {
            SetStatus("请先连接服务端。", "WarningBrush");
            return;
        }
        if (tab.ReportWindow is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = new AnnotationReportWindow(createReport(client)) { Owner = this, Icon = Icon };
        window.Title = $"标注报表 · {tab.Address}";
        tab.ReportWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(tab.ReportWindow, window)) tab.ReportWindow = null; };
        window.Show();
    }

    private void NgImageExport_Click(object sender, RoutedEventArgs e)
    {
        if (closed || ActiveOnlineTab is not { } tab || tab.Session.Client is not { } client)
        {
            SetStatus("请先连接服务端。", "WarningBrush");
            return;
        }
        if (tab.ExportWindow is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var endpoints = recentEndpoints.Concat(EndpointSettingsService.PresetEndpoints).ToArray();
        var model = new NgImageExportViewModel(client, endpoints, tab.Session.CreatePeer);
        var window = new NgImageExportWindow(model, tab.Session.ConnectionToken) { Owner = this, Icon = Icon };
        window.Title = $"导出 NG 图片 · {tab.Address}";
        tab.ExportWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(tab.ExportWindow, window)) tab.ExportWindow = null; };
        window.Show();
    }

    private void Logs_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        try
        {
            if (logViewer is { IsVisible: true })
            {
                if (logViewer.WindowState == WindowState.Minimized) logViewer.WindowState = WindowState.Normal;
                logViewer.Activate();
                return;
            }
            var window = new LogViewer(AppLogging.LogDirectory) { Owner = this, Icon = Icon };
            logViewer = window;
            window.Closed += (_, _) => { if (ReferenceEquals(logViewer, window)) logViewer = null; };
            window.Show();
            SetStatus("已打开日志查看器", "MutedBrush");
        }
        catch (Exception ex)
        {
            logViewer = null;
            Log.Error(ex, "打开日志查看器失败；目录 {LogDirectory}", AppLogging.LogDirectory);
            SetStatus("打开日志查看器失败：" + ex.Message, "DangerBrush");
        }
    }
}
