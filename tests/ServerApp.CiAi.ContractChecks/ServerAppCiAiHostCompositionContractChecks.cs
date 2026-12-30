using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ServerApp.CiAi;
using ServerApp.Host;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

public static class ServerAppCiAiHostCompositionContractChecks
{
    public static async Task RegistersOnlyReadOnlyStagingWhenPolicyIsExplicit()
    {
        using var directory = new TemporaryDirectory();
        var host = new ServerAppHostOptions(
            "127.0.0.1", 5080,
            Path.Combine(directory.Path, "mappings.jsonl"),
            Path.Combine(directory.Path, "notices.jsonl"),
            "serverapp-test-receiver",
            1024 * 1024,
            TimeSpan.FromSeconds(30));
        var options = new ServerAppCiAiHostOptions(
            ServerAppCiAiObserverProfiles.Repository,
            "refs/heads/master",
            new string('a', 40),
            Path.Combine(directory.Path, "admissions.jsonl"),
            Path.Combine(directory.Path, "approvals.jsonl"),
            ServerAppCiAiObserverProfiles.Development);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton(new JsonlCiAiRequestTaskMappingJournal(host.RequestTaskMappingJournalPath));
        services.AddServerAppCiAiProviderStaging(options);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        _ = provider.GetRequiredService<ServerAppCiAiProviderEvidenceStagingService>();
        _ = provider.GetRequiredService<JsonlServerAppCiAiEvidenceAdmissionLedger>();
        _ = provider.GetRequiredService<JsonlServerAppCiAiEvidenceApprovalLedger>();
        var credentials = provider.GetRequiredService<IServerAppCiAiGitHubCredentialProvider>();
        var anonymous = await credentials.GetReadTokenAsync(options.Repository, CancellationToken.None);
        if (anonymous is not null)
            throw new InvalidOperationException("Public ServerApp evidence reads unexpectedly requested or returned a token.");

        var crossRepositoryRejected = false;
        try
        {
            _ = await credentials.GetReadTokenAsync("TrentBest/AnotherRepository", CancellationToken.None);
        }
        catch (UnauthorizedAccessException)
        {
            crossRepositoryRejected = true;
        }
        if (!crossRepositoryRejected)
            throw new InvalidOperationException("Anonymous credential provider allowed cross-repository evidence reads.");

        if (provider.GetService<ServerAppCiAiEvidenceApprovalCoordinator>() is not null ||
            provider.GetService<IServerAppCiAiExecutionEvidenceAcceptor>() is not null)
            throw new InvalidOperationException("Read-only staging registration activated human approval or FSM_Execution acceptance.");
    }

    public static async Task RegistersExecutionAcceptanceOnlyWithCompleteOwnerPolicy()
    {
        using var directory = new TemporaryDirectory();
        var providerOptions = new ServerAppCiAiHostOptions(
            ServerAppCiAiObserverProfiles.Repository,
            "refs/heads/master",
            new string('a', 40),
            Path.Combine(directory.Path, "admissions.jsonl"),
            Path.Combine(directory.Path, "approvals.jsonl"),
            ServerAppCiAiObserverProfiles.Development);
        var executionOptions = new ServerAppCiAiExecutionHostOptions(
            Path.Combine(directory.Path, "tasks.jsonl"),
            Path.Combine(directory.Path, "repair-attempts.jsonl"),
            Path.Combine(directory.Path, "packet-receipts.jsonl"),
            TimeSpan.FromHours(1));
        var host = new ServerAppHostOptions(
            "127.0.0.1", 5080,
            Path.Combine(directory.Path, "mappings.jsonl"),
            Path.Combine(directory.Path, "notices.jsonl"),
            "serverapp-test-receiver",
            1024 * 1024,
            TimeSpan.FromSeconds(30));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton(new JsonlCiAiRequestTaskMappingJournal(host.RequestTaskMappingJournalPath));
        services.AddServerAppCiAiProviderStaging(providerOptions);
        services.AddServerAppCiAiExecutionAcceptance(executionOptions);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        _ = provider.GetRequiredService<ServerAppCiAiEvidenceApprovalCoordinator>();
        _ = provider.GetRequiredService<IServerAppCiAiExecutionEvidenceAcceptor>();
        var tasks = provider.GetRequiredService<JsonlWorkTaskStore>();
        if (tasks.GetAll().Count != 0)
            throw new InvalidOperationException("Host composition unexpectedly created or transitioned an Execution task.");
        var trust = provider.GetRequiredService<ServerAppCiAiProviderTrustPolicy>();
        trust.ValidateDispatch(providerOptions.Repository,
            providerOptions.ApprovedProtectedRef, providerOptions.ApprovedProtectedRevisionSha);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "serverapp-ci-ai-host-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
