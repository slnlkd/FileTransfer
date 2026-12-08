using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using RemoteFiles.Desktop;
using Transfer.Core.Remote;
using Transfer.Desktop;

namespace RemoteFiles.Client;

public partial class ReleaseServersWindow : Window
{
    internal sealed class ServerRow(PublishingServer server, string displayName) : INotifyPropertyChanged
    {
        public PublishingServer Server { get; } = server;
        public string DisplayName { get; } = displayName;
        public string Host => Server.Host;
        public string Endpoint => Server.Endpoint;
        public string Action { get; private set; } = "发布";
        public bool CanPublish { get; private set; }
        public string Status { get; private set; } = "正在核对…";
        public string Hint { get; private set; } = server.Endpoint;
        internal Version? RemoteVersion { get; set; }
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void Update(string action, bool canPublish, string status, string hint)
        {
            Action = action;
            CanPublish = canPublish;
            Status = status;
            Hint = hint;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    private readonly string repository;
    private readonly PublishingServer[] targets;
    private readonly ServerRow[] rows;
    private readonly CancellationTokenSource lifetime = new();
    private string preparedArtifact = "";
    private string version = "";
    private string packageHash = "";
    private string packageName = "";

    internal ReleaseServersWindow(string repository, PublishingServer[] servers, string artifact)
    {
        this.repository = repository;
        targets = servers;
        rows = servers.Select((server, index) => new ServerRow(server,
            string.IsNullOrWhiteSpace(server.Name) ? $"RCM-AI-{index + 1:00}" : server.Name)).ToArray();
        InitializeComponent();
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        SetArtifact(artifact);
        ServersList.ItemsSource = rows;
        Loaded += async (_, _) => await RefreshServersAsync();
        Closed += (_, _) => lifetime.Cancel();
    }

    private void SetArtifact(string artifact)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(artifact));
        var entry = manifest.RootElement;
        preparedArtifact = artifact;
        version = entry.GetProperty("version").GetString()!;
        packageHash = entry.GetProperty("sha256").GetString()!;
        packageName = entry.GetProperty("file").GetString()!;
        VersionText.Text = $"客户端 {version}";
        string notes = entry.GetProperty("notes").GetString() ?? "";
        string heading = $"客户端 {version}";
        NotesText.Text = notes.StartsWith(heading + "\n", StringComparison.Ordinal)
            ? notes[heading.Length..].TrimStart('\r', '\n') : notes;
    }

    private async Task RefreshServersAsync()
    {
        NewVersionButton.IsEnabled = false;
        await Task.WhenAll(rows.Select(RefreshServerAsync));
        if (!lifetime.IsCancellationRequested) NewVersionButton.IsEnabled = true;
    }

    private async Task RefreshServerAsync(ServerRow row)
    {
        // Capture the release so a response cannot be applied to a newer release.
        string expected = version, hash = packageHash, file = packageName;
        row.Update("发布", false, "正在核对…", row.Endpoint);
        try
        {
            var server = row.Server;
            var current = await new RemoteFileClient(server.Host, server.Port).CheckUpdateAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested || expected != version) return;
            if (!Version.TryParse(current.Version, out var active)) throw new IOException("服务器版本号无效。");
            row.RemoteVersion = active;
            int comparison = active.CompareTo(Version.Parse(expected));
            bool matches = comparison == 0 && current.FileName == file
                && string.Equals(current.Sha256, hash, StringComparison.OrdinalIgnoreCase);
            if (matches) row.Update("已发布", false, $"当前 {current.Version}", "版本与校验值一致，已发布");
            else if (comparison >= 0) row.Update("发布", false, $"当前 {current.Version}", comparison == 0
                ? "同版本更新包校验不一致，请检查服务器或创建新版本。" : "服务器已有更高版本。");
            else row.Update("发布", true, $"当前 {current.Version}", $"发布客户端 {expected}");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested && expected == version)
                row.Update("发布", true, "无法连接", ex.Message);
        }
    }

    private async void Publish_Click(object sender, RoutedEventArgs e)
    {
        var row = (ServerRow)((Button)sender).Tag;
        if (!row.CanPublish) return;
        if (new ReleaseMessageWindow(this, "确认发布", version, $"{row.DisplayName} · {row.Endpoint}", true).ShowDialog() != true) return;
        var progress = new LocalReleaseWindow(repository, [row.Server], preparedArtifact) { Owner = this, Icon = Icon };
        progress.ShowDialog();
        await RefreshServerAsync(row);
        if (progress.PublishedVersion is { } published)
            Toast.Show(this, $"{row.DisplayName} 发布成功 · {published}", ToastKind.Success);
    }

    private async void NewVersion_Click(object sender, RoutedEventArgs e)
    {
        string highest = rows.Select(row => row.RemoteVersion).OfType<Version>()
            .Append(Version.Parse(version)).Max()!.ToString(3);
        string suggested = LocalReleaseBuilder.NextVersion(repository, highest);
        var input = new NewReleaseVersionWindow(this, suggested);
        if (input.ShowDialog() != true || input.SelectedVersion is not { } requested) return;
        var preparation = new LocalReleaseWindow(repository, targets, requestedVersion: requested) { Owner = this, Icon = Icon };
        preparation.ShowDialog();
        if (preparation.PreparedArtifact is not { } artifact) return;
        SetArtifact(artifact);
        await RefreshServersAsync();
    }
}
