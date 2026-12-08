using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using RemoteFiles.Desktop;
using Serilog;
using Transfer.Core.Remote;
using Transfer.Desktop;

namespace RemoteFiles.Client;

public partial class LocalReleaseWindow : Window
{
    private readonly string repository;
    private readonly PublishingServer[] servers;
    private readonly string? existingArtifact;
    private readonly string? requestedVersion;
    private CancellationTokenSource? operation;
    private bool closeRequested;
    private string? logPath;
    internal string? PublishedVersion { get; private set; }
    internal string? PreparedArtifact { get; private set; }

    internal LocalReleaseWindow(string repository, PublishingServer[] servers, string? artifact = null, string? requestedVersion = null)
    {
        this.repository = repository;
        this.servers = servers;
        existingArtifact = artifact;
        this.requestedVersion = requestedVersion;
        InitializeComponent();
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        ProgressTitle.Text = artifact is null ? "正在准备发布版本" : "正在发布客户端更新";
        TargetText.Text = artifact is null ? "本地构建" : servers.Single().Endpoint;
        Loaded += StartOnce;
    }

    private async void StartOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= StartOnce;
        await ExecuteAsync();
    }

    private async void Retry_Click(object sender, RoutedEventArgs e) => await ExecuteAsync();

    private async Task ExecuteAsync()
    {
        if (operation is not null) return;
        using var source = new CancellationTokenSource();
        operation = source;
        ReleaseProgress.IsEnabled = true;
        ReleaseProgress.Visibility = ProgressValue.Visibility = Visibility.Visible;
        StageText.ToolTip = null;
        RetryButton.Visibility = Visibility.Collapsed;
        bool success = false;
        try
        {
            if (existingArtifact is null)
            {
                if (!LocalReleaseBuilder.IsRepository(repository))
                    throw new IOException("找不到本地源码目录，请检查 publishing.json 的 sourceDirectory 配置。");
                Report(0, "正在核对服务器版本…");
                var versions = await Task.WhenAll(servers.Select(server => ReadVersionAsync(server, source.Token)));
                source.Token.ThrowIfCancellationRequested();
                string highest = versions.OfType<Version>().DefaultIfEmpty(new Version(0, 0, 0)).Max()!.ToString(3);
                Report(2, "正在生成构建版本…");
                string nextVersion = LocalReleaseBuilder.NextVersion(repository, highest);
                string version = requestedVersion is null ? nextVersion : LocalReleaseBuilder.NormalizeVersion(requestedVersion);
                if (Version.Parse(version) < Version.Parse(nextVersion))
                    throw new IOException($"新版本需高于现有版本，建议 {nextVersion} 或更高版本。");
                ProgressTitle.Text = $"客户端 {version}";
                Report(3, "正在生成发布说明…");
                string notes = await LocalReleaseBuilder.GenerateNotesAsync(repository, version, source.Token);
                logPath = Path.Combine(repository, "artifacts", "publish", $"local-release-{version}-{Guid.NewGuid():N}.log");
                var progress = new Progress<(double Percent, string Status)>(update =>
                {
                    if (operation == source) Report(update.Percent, update.Status);
                });
                string artifact = await LocalReleaseBuilder.BuildAsync(repository, version, notes, logPath, progress, source.Token);
                source.Token.ThrowIfCancellationRequested();
                await LocalReleaseSession.SaveAsync(repository, artifact);
                PreparedArtifact = artifact;
                Report(100, "构建完成，正在打开发布窗口…");
            }
            else
            {
                var server = servers.Single();
                using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(existingArtifact, source.Token));
                string version = manifest.RootElement.GetProperty("version").GetString()!;
                ProgressTitle.Text = $"客户端 {version}";
                Report(0, "正在校验更新包…");
                var status = new Progress<string>(message =>
                {
                    if (operation == source) Report(message.StartsWith("正在切换", StringComparison.Ordinal) ? 97 : ReleaseProgress.Value, message);
                });
                var progress = new Progress<double>(value =>
                {
                    if (operation == source) Report(Math.Max(ReleaseProgress.Value, value * 0.95), "正在上传更新包…");
                });
                PublishedVersion = await RemoteClientUpdatePublisher.PublishAsync(new(server.Host, server.Port),
                    server.Directory, existingArtifact, status, progress, source.Token);
                Report(100, $"客户端 {PublishedVersion} 已发布，服务器已确认。");
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            }
            success = true;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            ProgressTitle.Text = "操作已取消";
            StageText.Text = "本次操作已结束。";
        }
        catch (Exception ex)
        {
            ProgressTitle.Text = existingArtifact is null ? "构建失败" : "发布失败";
            StageText.Text = ex.Message.StartsWith("无法连接服务端", StringComparison.Ordinal)
                ? "无法连接，请确认服务已启动且网络可达。" : ex.Message;
            StageText.ToolTip = ex.Message;
            ReleaseProgress.Visibility = ProgressValue.Visibility = Visibility.Collapsed;
            Log.Warning(ex, "准备或发布客户端更新失败");
        }
        finally
        {
            operation = null;
            ReleaseProgress.IsEnabled = false;
            RetryButton.Visibility = success ? Visibility.Collapsed : Visibility.Visible;
            if (!success && logPath is not null)
            {
                LogPathBox.Text = logPath;
                LogPathBox.Visibility = Visibility.Visible;
            }
        }
        if (success || closeRequested) Close();
    }

    private static async Task<Version?> ReadVersionAsync(PublishingServer server, CancellationToken ct)
    {
        try
        {
            var info = await new RemoteFileClient(server.Host, server.Port).CheckUpdateAsync(ct);
            return Version.TryParse(info.Version, out var version) && version.Build >= 0 && version.Revision < 0 ? version : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Warning(ex, "准备版本时无法读取服务器版本；服务器 {Endpoint}", server.Endpoint);
            return null;
        }
    }

    private void Report(double percent, string status)
    {
        ReleaseProgress.Value = percent;
        ProgressValue.Text = $"{percent:F0}%";
        StageText.Text = status;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (operation is not null)
        {
            e.Cancel = true;
            closeRequested = true;
            StageText.Text = "正在取消…";
            operation.Cancel();
        }
        base.OnClosing(e);
    }
}
