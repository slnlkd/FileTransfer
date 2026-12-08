using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

public partial class MainWindow
{
    private bool openingRelease;
    private void ConfigureUpdatePublishing()
    {
        string repository = LocalReleaseBuilder.FindLocalRepository();
        string path = Path.Combine(AppContext.BaseDirectory, "publishing.json");
        if (!File.Exists(path))
        {
            if (repository.Length == 0) return;
            path = Path.Combine(repository, "RemoteFiles.Client", "publishing.json");
        }
        if (!File.Exists(path)) return;
        LocalPublishingSettings? settings;
        try { settings = JsonSerializer.Deserialize<LocalPublishingSettings>(File.ReadAllText(path), JsonSerializerOptions.Web); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning(ex, "无法读取本机发布配置；文件 {PublishingSettingsPath}", path);
            return;
        }
        if (settings is not { Enabled: true }) return;
        var glyph = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource("PublishUpdateGeometry"),
            Style = (Style)FindResource("SmallIconGlyph")
        };
        var button = new Button
        {
            Content = glyph,
            Margin = new Thickness(0, 0, 2, 0),
            ToolTip = "发布更新",
            Style = (Style)FindResource("RoundIconButton")
        };
        AutomationProperties.SetName(button, "发布更新");
        button.Click += (_, _) => PublishUpdate(path, repository);
        WindowActions.Children.Insert(0, button);
    }

    private async void PublishUpdate(string settingsPath, string repository)
    {
        if (connecting || Browser.IsBusy || openingRelease) return;
        LocalPublishingSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<LocalPublishingSettings>(File.ReadAllText(settingsPath), JsonSerializerOptions.Web)
                ?? throw new IOException("发布配置为空。");
            if (!settings.Enabled) return;
            settings.GetServers();
            repository = settings.ResolveSourceDirectory(settingsPath, repository);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetStatus(ex.Message, ThemeBrush("DangerBrush"));
            return;
        }
        openingRelease = true;
        try
        {
            string root = repository;
            string? artifact;
            try { artifact = await LocalReleaseSession.LoadAsync(root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                SetStatus(ex.Message, ThemeBrush("DangerBrush"));
                return;
            }
            if (artifact is null)
            {
                var preparation = new LocalReleaseWindow(root, settings.GetServers()) { Owner = this, Icon = Icon };
                preparation.ShowDialog();
                artifact = preparation.PreparedArtifact;
            }
            if (artifact is null) return;
            var window = new ReleaseServersWindow(root, settings.GetServers(), artifact)
                { Owner = this, Icon = Icon };
            window.ShowDialog();
        }
        finally { openingRelease = false; }
    }
}
