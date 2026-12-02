using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Trusted observer profiles for workflows that ServerApp is explicitly configured to accept.
/// The profile binds the workflow path, required job identity, and artifact naming contract. Candidate-checkout step names are separately bound by the persisted dispatch mapping.
/// </summary>
public static class ServerAppCiAiEvidenceProfiles
{
    // Receiver-side capability policy for the canonical ciai.workflow-evidence packet.
    // This is not a claim that CiAi currently ships a packet-specific notice enqueuer.
    public const string WorkflowEvidenceCapabilityId = "ciai.workflow-evidence";
    public const string WorkflowEvidenceCapabilityVersion = "initial";

    public static CiWorkflowObserverProfile ExecutionDefault { get; } = new(
        id: "execution-fsm-api-probe-v1",
        workflowPath: ".github/workflows/execution-fsm-api-probe.yml",
        provenanceArtifactNameTemplate: "ciai-workflow-provenance-{attempt}",
        testArtifactNameTemplate: "ciai-test-results-{attempt}",
        provenanceEntryName: "workflow-provenance.json",
        trxEntryName: "results.trx",
        testProviderLabel: "dotnet-vstest",
        requiredJobKey: "fsm-api-proof",
        requiredJobName: "Build, execute, and capture state evidence",
        resolutionStepName: "Resolve candidate",
        verificationStepName: "Verify candidate checkout");

    /// <summary>
    /// Trusted observer profile for the first raWWar ADP pilot. The workflow and artifact
    /// identities match the repository's exact build.yml producer contract.
    /// </summary>
    public static CiWorkflowObserverProfile RaWWar { get; } = CiWorkflowObserverProfile.RaWWar;
}


/// <summary>
/// Host-owned projection of the immutable request/operation/idempotency tuple.
/// CiAi carries these values on its ArtifactManifest; this record is not a producer SDK type.
/// </summary>
public sealed record ServerAppCiAiDeliveryIdentity(
    string RequestId,
    string OperationId,
    string IdempotencyKey);

/// <summary>
/// Resolves the provider's event/head SHA from the persisted exact-run binding.
/// This is deliberately distinct from the trusted workflow-definition SHA.
/// </summary>
public static class ServerAppCiAiEvidenceIdentity
{
    public static string ResolveProviderEventSha(
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding runBinding)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(runBinding);
        mapping.Validate();
        runBinding.ValidateAgainst(mapping);
        return runBinding.EventSha ?? mapping.TrustedEventSha ?? mapping.TrustedWorkflowSha;
    }

    /// <summary>
    /// Preserves the exact pre-dispatch identity when projecting a host request into CiAi's
    /// ArtifactManifest identity fields. Never generate replacement identities at publication time.
    /// </summary>
    public static ServerAppCiAiDeliveryIdentity CreateDeliveryIdentity(CiAiRequestTaskMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        mapping.Validate();
        return new ServerAppCiAiDeliveryIdentity(
            mapping.RequestId, mapping.OperationId, mapping.IdempotencyKey);
    }
}
