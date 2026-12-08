using System.IO;

namespace RemoteFiles.Client;

internal sealed record PublishingServer(string Host, int Port, string Directory, string? Name = null)
{
    public string Endpoint => $"{Host}:{Port}";

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host) || Host != Host.Trim() || Host.IndexOfAny(['/', '\\', ' ']) >= 0
            || Port is < 1 or > 65535 || string.IsNullOrWhiteSpace(Directory)
            || Directory.Contains('\\') || Directory.Split('/').Any(part => part is "" or "." or "..")
            || !Directory.EndsWith("/updates", StringComparison.OrdinalIgnoreCase))
            throw new IOException("publishing.json 中的服务器地址、端口或相对发布目录无效。");
    }
}

internal sealed record LocalPublishingSettings(bool Enabled = false, string? SourceDirectory = null, PublishingServer[]? Servers = null)
{
    internal string ResolveSourceDirectory(string settingsPath, string repository)
    {
        if (string.IsNullOrWhiteSpace(SourceDirectory))
        {
            if (LocalReleaseBuilder.IsRepository(repository)) return repository;
            throw new IOException("请在 publishing.json 中设置 sourceDirectory，指向包含 FileTransfer.sln 的源码目录。");
        }
        string root;
        try { root = Path.GetFullPath(SourceDirectory, Path.GetDirectoryName(Path.GetFullPath(settingsPath))!); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new IOException("publishing.json 中的 sourceDirectory 路径无效。", ex);
        }
        if (!LocalReleaseBuilder.IsRepository(root))
            throw new IOException("sourceDirectory 必须指向包含 FileTransfer.sln 和 Local/publish-update.ps1 的源码目录。");
        return root;
    }

    internal PublishingServer[] GetServers()
    {
        if (Servers is not { Length: > 0 }) throw new IOException("请在 publishing.json 中配置 servers。");
        foreach (var server in Servers)
        {
            if (server is null) throw new IOException("服务器配置不能为空。");
            server.Validate();
        }
        if (Servers.Select(server => server.Endpoint).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Servers.Length)
            throw new IOException("publishing.json 中存在重复的发布服务器。");
        return Servers;
    }
}
