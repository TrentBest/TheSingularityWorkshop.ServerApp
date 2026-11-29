using Microsoft.Extensions.DependencyInjection;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Registers the ServerApp evidence consumer as a single composition root. The host supplies
/// its hardened artifact transport, exact provider observer/downloader, workflow reader, durable
/// mapping/receipt/packet stores, and observer profile; this factory binds them to the registered
/// producer identity and producer repository from the OIDC configuration.
/// </summary>
public static class ServerAppCiAiEvidenceHostServiceCollectionExtensions
{
    public static IServiceCollection AddServerAppCiAiEvidenceHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(serviceProvider =>
        {
            var settings = serviceProvider.GetRequiredService<ServerAppOidcSettings>();
            return new ServerAppCiAiEvidenceHost(
                serviceProvider.GetRequiredService<JsonlCiAiRequestTaskMappingJournal>(),
                serviceProvider.GetRequiredService<JsonlCiAiArtifactNoticeReceiptLedger>(),
                serviceProvider.GetRequiredService<ICiAiArtifactTransport>(),
                settings.RegisteredProducerIdentity,
                settings.ProducerRepository,
                serviceProvider.GetRequiredService<IExecutionCiAiProviderRunObserver>(),
                serviceProvider.GetRequiredService<IGitHubActionsArtifactArchiveDownloader>(),
                serviceProvider.GetRequiredService<IGitHubActionsWorkflowDefinitionReader>(),
                serviceProvider.GetRequiredService<JsonlCiAiWorkflowEvidencePacketStore>(),
                serviceProvider.GetRequiredService<CiWorkflowObserverProfile>());
        });
        return services;
    }
}
