using TheSingularityWorkshop.CiAi;

namespace ServerApp.CiAi;

/// <summary>
/// The immutable ServerApp development producer contract shared by CI, the provider observer,
/// and host composition. This profile describes artifact shape; it is not a trust decision.
/// </summary>
public static class ServerAppCiAiObserverProfiles
{
    public const string Repository = "TrentBest/TheSingularityWorkshop.ServerApp";

    public static CiWorkflowObserverProfile Development { get; } = new(
        "serverapp-development-v1",
        ".github/workflows/ci.yml",
        "serverapp-workflow-provenance-{runId}-{attempt}",
        "serverapp-test-results-{runId}-{attempt}",
        "workflow-provenance.json",
        "results.trx",
        "ServerApp CiAi contract checks",
        "build-and-contract-checks",
        "build-and-contract-checks");
}
