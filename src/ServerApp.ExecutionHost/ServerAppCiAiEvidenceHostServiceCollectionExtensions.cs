using Microsoft.Extensions.DependencyInjection;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Registers the ServerApp evidence consumer as a composition root. The listening host supplies
/// hardened transport/provider adapters, durable journals, packet storage, and the observer profile.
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
                serviceProvider.GetRequiredService<IExecutionCiAiProviderRunObserver>(),
                serviceProvider.GetRequiredService<IGitHubActionsArtifactArchiveDownloader>(),
                serviceProvider.GetRequiredService<IGitHubActionsWorkflowDefinitionReader>(),
                serviceProvider.GetRequiredService<JsonlCiAiWorkflowEvidencePacketStore>(),
                serviceProvider.GetRequiredService<CiWorkflowObserverProfile>());
        });
        return services;
    }
}
