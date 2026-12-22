using Microsoft.Extensions.DependencyInjection;
using Transfer.Core.Remote;

namespace RemoteFiles.Client;

/// <summary>远程客户端唯一的默认依赖组装入口，每个应用实例拥有一个容器。</summary>
public sealed class ClientServices : IDisposable
{
    private readonly ServiceProvider provider;
    private ClientServices(ServiceProvider provider) => this.provider = provider;

    public static ClientServices Create(string settingsPath)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IEndpointSettingsService>(new EndpointSettingsService(settingsPath));
        services.AddSingleton<IRemoteFileClientFactory, RemoteFileClientFactory>();
        services.AddSingleton<IClientUpdateService, ClientUpdateService>();
        services.AddSingleton<Func<RemoteFileClient, AnnotationReportViewModel>>(_ => CreateReportModel);
        services.AddSingleton(services => new MainWindow(
            services.GetRequiredService<IEndpointSettingsService>(),
            services.GetRequiredService<IClientUpdateService>(),
            services.GetRequiredService<Func<RemoteFileClient, AnnotationReportViewModel>>(),
            () => new ClientSession(services.GetRequiredService<IRemoteFileClientFactory>())));
        return new(services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }));
    }

    public MainWindow CreateMainWindow() => provider.GetRequiredService<MainWindow>();
    internal IEndpointSettingsService Endpoints => provider.GetRequiredService<IEndpointSettingsService>();
    internal IClientUpdateService Updates => provider.GetRequiredService<IClientUpdateService>();
    internal Func<ClientSession> CreateSessionFactory() => () => new ClientSession(provider.GetRequiredService<IRemoteFileClientFactory>());
    internal Func<RemoteFileClient, AnnotationReportViewModel> ReportModels => provider.GetRequiredService<Func<RemoteFileClient, AnnotationReportViewModel>>();
    internal static AnnotationReportViewModel CreateReportModel(RemoteFileClient client) => new(new AnnotationReportQuery(client));
    public void Dispose() => provider.Dispose();
}
