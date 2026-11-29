using Microsoft.Extensions.DependencyInjection;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Registers the concrete GitHub App read adapters consumed by the evidence host. The host
/// supplies the GitHub API HttpClient, App installation configuration from its chosen secret
/// store, and an explicit map of pinned HTTPS artifact-origin clients. No credential storage
/// provider or artifact storage provider is selected here.
/// </summary>
public static class ServerAppGitHubActionsAdapterServiceCollectionExtensions
{
    public static IServiceCollection AddServerAppGitHubActionsReadAdapters(
        this IServiceCollection services,
        HttpClient githubApiClient,
        IGitHubAppInstallationConfiguration appConfiguration,
        CiWorkflowObserverProfile observerProfile,
        IReadOnlyDictionary<string, HttpClient> artifactClientsByOrigin)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(githubApiClient);
        ArgumentNullException.ThrowIfNull(appConfiguration);
        ArgumentNullException.ThrowIfNull(observerProfile);
        ArgumentNullException.ThrowIfNull(artifactClientsByOrigin);
        if (artifactClientsByOrigin.Count == 0)
            throw new ArgumentException("At least one explicitly pinned artifact HTTPS origin is required.", nameof(artifactClientsByOrigin));

        var adapters = GitHubAppCiAiHostAdapters.Create(
            githubApiClient, appConfiguration, observerProfile);
        services.AddSingleton(adapters);
        services.AddSingleton(observerProfile);
        services.AddSingleton<IGitHubActionsReadCredentialProvider>(adapters.Credentials);
        services.AddSingleton<IGitHubActionsWorkflowDispatchCredentialProvider>(adapters.Credentials);
        services.AddSingleton<IGitHubActionsWorkflowDefinitionReader>(adapters.WorkflowDefinitionReader);
        services.AddSingleton<IExecutionCiAiDispatchHostObservationProvider>(adapters.DispatchObservationProvider);
        services.AddSingleton<IExecutionCiAiProviderRunObserver>(
            new ExecutionCiAiProviderRunObserver(githubApiClient, adapters.Credentials));
        services.AddSingleton<IGitHubActionsArtifactArchiveDownloader>(
            new GitHubActionsArtifactArchiveDownloader(artifactClientsByOrigin, adapters.Credentials));
        return services;
    }
}
