namespace RemoteFiles.Desktop;

internal static class RemoteEndpointLabel
{
    public static string Format(string host, int port) =>
        host.Contains(':') ? $"[{host.Trim('[', ']')}]:{port}" : $"{host}:{port}";
}
