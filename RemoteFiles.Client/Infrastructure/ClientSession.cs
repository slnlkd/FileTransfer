using Transfer.Core.Remote;

namespace RemoteFiles.Client;

public interface IRemoteFileClientFactory
{
    RemoteFileClient Create(string host, int port);
}

public sealed class RemoteFileClientFactory : IRemoteFileClientFactory
{
    public RemoteFileClient Create(string host, int port) => new(host, port);
}

/// <summary>主窗口独享的连接会话，由 UI 线程切换端点和释放。</summary>
public sealed class ClientSession : IDisposable
{
    private readonly IRemoteFileClientFactory factory;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? connection;
    private bool disposed;

    public ClientSession(IRemoteFileClientFactory factory)
    {
        this.factory = factory;
        LifetimeToken = lifetime.Token;
    }

    public CancellationToken LifetimeToken { get; }
    public CancellationToken ConnectionToken => connection?.Token ?? LifetimeToken;
    public RemoteFileClient? Client { get; private set; }

    internal RemoteFileClient CreatePeer(string host, int port) => factory.Create(host, port);

    public RemoteFileClient BeginConnection(string host, int port)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var endpoint = factory.Create(host, port);
        Disconnect();
        connection = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        return Client = endpoint;
    }

    public void Disconnect()
    {
        var previous = connection;
        connection = null;
        Client = null;
        if (previous is null) return;
        try { previous.Cancel(); }
        finally { previous.Dispose(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { lifetime.Cancel(); }
        finally
        {
            try { Disconnect(); }
            finally { lifetime.Dispose(); }
        }
    }
}
