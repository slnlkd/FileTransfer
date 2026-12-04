using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

public partial class MainWindow
{
    partial void ConfigureUpdatePublishing()
    {
        IsPublishingEdition = true;
        Title += " · 发布专用";
        var button = new Button
        {
            Content = "发布更新",
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "在服务端 updates 目录发布客户端更新",
            Style = (Style)FindResource("ConnectToolbarButton")
        };
        button.Click += PublishUpdate_Click;
        WindowActions.Children.Insert(0, button);
    }

    private async void PublishUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (connecting || Browser.IsBusy || updatePublish is not null) return;
        if (connectedPort == 0)
        {
            SetStatus("请先连接要发布更新的服务端。", ThemeBrush("WarningBrush"));
            return;
        }
        string target = Browser.CurrentDirectory;
        if (!Path.GetFileName(target).Equals("updates", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("请先打开服务端的 updates 目录，再点击发布更新。", ThemeBrush("WarningBrush"));
            return;
        }
        string endpoint = EndpointSettingsService.FormatEndpoint(connectedHost, connectedPort);
        var dialog = new OpenFileDialog
        {
            Title = $"发布客户端更新到 {endpoint} / {target}",
            Filter = "GitHub 客户端更新产物或清单 (*.zip;manifest.json)|*.zip;manifest.json"
        };
        if (dialog.ShowDialog(this) != true) return;

        using var publish = new CancellationTokenSource();
        updatePublish = publish;
        var button = (Button)sender;
        button.IsEnabled = ConnectButton.IsEnabled = Browser.IsEnabled = UpdateBadge.IsEnabled = false;
        string stage = "正在校验客户端更新包…";
        UpdateBrowserProgress(stage, 0, true, true);
        SetStatus(stage, ThemeBrush("MutedBrush"));
        string? version = null;
        try
        {
            var status = new Progress<string>(text =>
            {
                if (updatePublish != publish) return;
                stage = text;
                UpdateBrowserProgress(stage, 0, true, true);
                SetStatus(stage, ThemeBrush("MutedBrush"));
            });
            var progress = new Progress<double>(percent =>
            {
                if (updatePublish == publish) UpdateBrowserProgress(stage, percent, false, true);
            });
            version = await RemoteClientUpdatePublisher.PublishAsync(new(connectedHost, connectedPort), target,
                dialog.FileName, status, progress, publish.Token);
        }
        catch (OperationCanceledException) when (publish.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Warning(ex, "发布客户端更新失败；服务端 {Endpoint}，目录 {Target}", endpoint, target);
            SetStatus("发布更新失败：" + ex.Message, ThemeBrush("DangerBrush"));
        }
        finally
        {
            updatePublish = null;
            button.IsEnabled = ConnectButton.IsEnabled = Browser.IsEnabled = UpdateBadge.IsEnabled = true;
            UpdateBrowserProgress("", 0, false, false);
        }
        if (version is null || publish.IsCancellationRequested) return;
        await Browser.RefreshDirectoryAsync();
        SetStatus($"客户端 {version} 已发布到 {endpoint}。", ThemeBrush("SuccessBrush"));
        _ = CheckForUpdatesAsync(true);
    }
}
