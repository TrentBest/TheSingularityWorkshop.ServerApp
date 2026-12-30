using Microsoft.Extensions.Configuration;
using ServerApp.CiAi;
using ServerApp.Host;

public static class ServerAppCiAiHostOptionsContractChecks
{
    public static Task AbsentConfigurationKeepsProviderStagingDisabled()
    {
        var options = ServerAppCiAiHostOptions.FromConfiguration(
            new ConfigurationBuilder().Build(), HostOptions());
        if (options is not null)
            throw new InvalidOperationException("Absent provider policy unexpectedly enabled staging configuration.");
        return Task.CompletedTask;
    }

    public static Task CompleteConfigurationBindsTheVerifiedDevelopmentProfile()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/TheSingularityWorkshop.ServerApp",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = "refs/heads/development",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
            ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/ciai-admissions.jsonl",
            ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/ciai-approvals.jsonl"
        });
        var options = ServerAppCiAiHostOptions.FromConfiguration(configuration, HostOptions());
        if (options is null ||
            options.Repository != "TrentBest/TheSingularityWorkshop.ServerApp" ||
            options.ApprovedProtectedRef != "refs/heads/development" ||
            options.ApprovedProtectedRevisionSha != new string('a', 40) ||
            options.ObserverProfile.Id != "serverapp-development-v1" ||
            options.ObserverProfile.RequiredJobKey != "build-and-contract-checks")
            throw new InvalidOperationException("Complete host policy did not bind the exact verified development observer profile.");

        var trustPolicy = new ServerAppCiAiProviderTrustPolicy(
            options.Repository, options.ApprovedProtectedRef, options.ApprovedProtectedRevisionSha);
        trustPolicy.ValidateDispatch(
            options.Repository, options.ApprovedProtectedRef, options.ApprovedProtectedRevisionSha);
        foreach (var substitution in new[]
        {
            (Repository: options.Repository, Ref: options.ApprovedProtectedRef, Sha: new string('b', 40)),
            (Repository: options.Repository, Ref: "refs/heads/attacker", Sha: options.ApprovedProtectedRevisionSha),
            (Repository: "attacker/ServerApp", Ref: options.ApprovedProtectedRef, Sha: options.ApprovedProtectedRevisionSha)
        })
        {
            var rejected = false;
            try
            {
                trustPolicy.ValidateDispatch(substitution.Repository, substitution.Ref, substitution.Sha);
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }
            if (!rejected)
                throw new InvalidOperationException("Persisted dispatch substituted the immutable host-approved trust baseline.");
        }
        return Task.CompletedTask;
    }

    public static Task PartialAndUnsafeConfigurationFailsClosed()
    {
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/TheSingularityWorkshop.ServerApp"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/../ServerApp",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = "refs/heads/development",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
            ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/admissions.jsonl",
            ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/approvals.jsonl"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/ServerApp",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = "refs/tags/v1",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
            ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/admissions.jsonl",
            ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/approvals.jsonl"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/ServerApp",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = "refs/heads/development",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
            ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/shared.jsonl",
            ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/shared.jsonl"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/..",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = "refs/heads/development",
            ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
            ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/admissions.jsonl",
            ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/approvals.jsonl"
        });
        foreach (var invalidRef in new[]
        {
            "refs/heads/development.lock",
            "refs/heads/feature?",
            "refs/heads/feature/@{candidate}",
            "refs/heads/trailing/",
            "refs/heads/.hidden"
        })
        {
            ExpectInvalid(new Dictionary<string, string?>
            {
                ["ServerApp:CiAi:Provider:Repository"] = "TrentBest/ServerApp",
                ["ServerApp:CiAi:Provider:ApprovedProtectedRef"] = invalidRef,
                ["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"] = new string('a', 40),
                ["ServerApp:CiAi:EvidenceAdmissionLedgerPath"] = "/var/lib/serverapp/admissions.jsonl",
                ["ServerApp:CiAi:EvidenceApprovalLedgerPath"] = "/var/lib/serverapp/approvals.jsonl"
            });
        }
        return Task.CompletedTask;
    }

    private static void ExpectInvalid(IReadOnlyDictionary<string, string?> values)
    {
        var rejected = false;
        try
        {
            _ = ServerAppCiAiHostOptions.FromConfiguration(Configuration(values), HostOptions());
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        if (!rejected)
            throw new InvalidOperationException("Invalid CiAi host policy configuration was accepted.");
    }

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static ServerAppHostOptions HostOptions() => new(
        "127.0.0.1", 5080,
        "/var/lib/serverapp/mappings.jsonl",
        "/var/lib/serverapp/notices.jsonl",
        "test-receiver",
        1024 * 1024,
        TimeSpan.FromSeconds(30));
}
