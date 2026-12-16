using ServerApp.CiAi;
using TheSingularityWorkshop.CiAi;

public static class ServerAppCiAiProviderObservationContractChecks
{
    public static async Task RejectsMalformedIdentityBeforeCredentialAccess()
    {
        var credentials = new CountingCredentialProvider();
        using var client = new HttpClient(new NeverSendHandler());
        var profile = new CiWorkflowObserverProfile(
            "serverapp-test-v1",
            ".github/workflows/ci.yml",
            "serverapp-provenance-{runId}-{attempt}",
            "serverapp-results-{runId}-{attempt}",
            "workflow-provenance.json",
            "results.trx",
            "GitHub Actions",
            "contract",
            "contract");
        var observer = new ServerAppCiAiProviderRunObserver(client, credentials, profile);
        var request = new ServerAppCiAiProviderRunRequest(
            "TrentBest/ServerApp",
            ".github/workflows/ci.yml",
            "not-a-full-sha",
            42,
            1,
            "workflow_dispatch",
            "refs/heads/development",
            "refs/heads/development");

        var rejected = false;
        try
        {
            await observer.ObserveAsync(request);
        }
        catch (ArgumentException)
        {
            rejected = true;
        }

        if (!rejected)
            throw new InvalidOperationException("Malformed provider SHA was not rejected.");
        if (credentials.Calls != 0)
            throw new InvalidOperationException("Malformed run identity reached the credential provider.");
    }

    private sealed class CountingCredentialProvider : IServerAppCiAiGitHubCredentialProvider
    {
        public int Calls { get; private set; }

        public ValueTask<string?> GetReadTokenAsync(string repository, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult<string?>(null);
        }
    }

    private sealed class NeverSendHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Invalid provider identity reached the network.");
    }
}
