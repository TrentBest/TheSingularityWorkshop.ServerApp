using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServerApp.CiAi;

namespace ServerApp.Host;

/// <summary>
/// Anonymous, read-only GitHub access for the configured public ServerApp repository.
/// It never manufactures or retrieves a credential and refuses cross-repository use.
/// </summary>
public sealed class AnonymousServerAppCiAiGitHubCredentialProvider : IServerAppCiAiGitHubCredentialProvider
{
    private readonly string _repository;

    public AnonymousServerAppCiAiGitHubCredentialProvider(string repository)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        if (!string.Equals(repository, ServerAppCiAiObserverProfiles.Repository, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Anonymous provider access is restricted to the public ServerApp repository.", nameof(repository));
        _repository = repository;
    }

    public ValueTask<string?> GetReadTokenAsync(string repository, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(repository, _repository, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Anonymous GitHub provider access is bound to the configured ServerApp repository.");
        return ValueTask.FromResult<string?>(null);
    }
}

/// <summary>
/// Conditionally composes the read-only provider observation and evidence-staging services.
/// No endpoint, human approval coordinator, Execution acceptor, or task-transition service is
/// registered here. Absence of explicit host policy leaves the pipeline disabled.
/// </summary>
public static class ServerAppCiAiHostServiceCollectionExtensions
{
    public static IServiceCollection AddServerAppCiAiProviderStaging(
        this IServiceCollection services,
        ServerAppCiAiHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddSingleton(options.ObserverProfile);
        services.TryAddSingleton<IServerAppCiAiGitHubCredentialProvider>(
            _ => new AnonymousServerAppCiAiGitHubCredentialProvider(options.Repository));

        services.AddHttpClient("ServerAppCiAiProvider");
        services.AddHttpClient("ServerAppCiAiWorkflowDefinitions")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.TryAddSingleton<IServerAppCiAiProviderRunObserver>(serviceProvider =>
            new ServerAppCiAiProviderRunObserver(
                serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("ServerAppCiAiProvider"),
                serviceProvider.GetRequiredService<IServerAppCiAiGitHubCredentialProvider>(),
                serviceProvider.GetRequiredService<TheSingularityWorkshop.CiAi.CiWorkflowObserverProfile>(),
                serviceProvider.GetRequiredService<TimeProvider>()));

        services.TryAddSingleton<IServerAppCiAiWorkflowDefinitionReader>(serviceProvider =>
            new GitHubApiServerAppCiAiWorkflowDefinitionReader(
                serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("ServerAppCiAiWorkflowDefinitions"),
                serviceProvider.GetRequiredService<IServerAppCiAiGitHubCredentialProvider>()));

        services.TryAddSingleton(serviceProvider =>
            new JsonlServerAppCiAiEvidenceAdmissionLedger(options.EvidenceAdmissionLedgerPath));
        services.TryAddSingleton(serviceProvider =>
            new JsonlServerAppCiAiEvidenceApprovalLedger(
                options.EvidenceApprovalLedgerPath,
                options.ObserverProfile,
                serviceProvider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(new ServerAppCiAiProviderTrustPolicy(
            options.Repository,
            options.ApprovedProtectedRef,
            options.ApprovedProtectedRevisionSha));
        services.TryAddSingleton<ServerAppCiAiProviderEvidenceStagingService>();

        return services;
    }
}
