using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

/// <summary>
/// Immutable host-owned trust baseline applied to every persisted dispatch before provider
/// access. A dispatch cannot silently select a different protected workflow revision.
/// </summary>
public sealed record ServerAppCiAiProviderTrustPolicy(
    string Repository,
    string ApprovedProtectedRef,
    string ApprovedProtectedRevisionSha)
{
    public void ValidateDispatch(string repository, string trustedWorkflowRef, string trustedWorkflowSha)
    {
        if (!string.Equals(repository, Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(trustedWorkflowRef, ApprovedProtectedRef, StringComparison.Ordinal) ||
            !string.Equals(trustedWorkflowSha, ApprovedProtectedRevisionSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException(
                "Persisted dispatch trust baseline does not match the immutable host-approved repository and protected workflow revision.");
    }
}

/// <summary>
/// Independently retrieved workflow bytes for the run revision and the host-approved
/// protected revision. The reader must bind each byte response to the exact supplied SHA.
/// </summary>
public sealed record ServerAppCiAiWorkflowDefinitionBytes(
    string Repository,
    string WorkflowPath,
    string RunWorkflowRef,
    string RunWorkflowSha,
    string ApprovedProtectedRef,
    string ApprovedProtectedRevisionSha,
    ReadOnlyMemory<byte> AtRunRevision,
    ReadOnlyMemory<byte> AtApprovedRevision);

/// <summary>
/// Host-supplied source for workflow definitions. Implementations must fetch by immutable SHA,
/// reject redirects or content that cannot be bound to the requested repository/path/SHA,
/// and use only read-scoped provider credentials.
/// </summary>
public interface IServerAppCiAiWorkflowDefinitionReader
{
    Task<ServerAppCiAiWorkflowDefinitionBytes> ReadAsync(
        string repository,
        string workflowPath,
        string runWorkflowRef,
        string runWorkflowSha,
        string approvedProtectedRef,
        string approvedProtectedRevisionSha,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Result of independently observing and durably staging one exact CiAi provider run.
/// Staging is not human approval and does not apply a decision to an Execution task.
/// </summary>
public sealed record ServerAppCiAiStagedProviderEvidence(
    CiAiRequestTaskMappingSnapshot Dispatch,
    ServerAppCiAiProviderRunRequest ProviderRequest,
    ServerAppCiAiProviderRunObservation Observation,
    ServerAppCiAiProviderEvidenceComposition Composition,
    ServerAppCiAiEvidenceAdmissionResult Admission);

/// <summary>
/// Joins the host-owned dispatch journal to the read-only provider observer, bounded artifact
/// downloader, protected-workflow reader, V1 packet composer, and durable packet ledger.
/// All identity and policy inputs are resolved from the persisted dispatch plus the constructor's
/// host-registered observer profile. Producer notice fields never construct the provider request.
/// This service deliberately has no task coordinator or human-approval bypass.
/// </summary>
public sealed class ServerAppCiAiProviderEvidenceStagingService
{
    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly IServerAppCiAiProviderRunObserver _provider;
    private readonly IServerAppCiAiWorkflowDefinitionReader _workflowReader;
    private readonly JsonlServerAppCiAiEvidenceAdmissionLedger _admissions;
    private readonly CiWorkflowObserverProfile _profile;
    private readonly TimeProvider _timeProvider;
    private readonly ServerAppCiAiProviderTrustPolicy _trustPolicy;

    public ServerAppCiAiProviderEvidenceStagingService(
        JsonlCiAiRequestTaskMappingJournal mappings,
        IServerAppCiAiProviderRunObserver provider,
        IServerAppCiAiWorkflowDefinitionReader workflowReader,
        JsonlServerAppCiAiEvidenceAdmissionLedger admissions,
        CiWorkflowObserverProfile profile,
        ServerAppCiAiProviderTrustPolicy trustPolicy,
        TimeProvider? timeProvider = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _workflowReader = workflowReader ?? throw new ArgumentNullException(nameof(workflowReader));
        _admissions = admissions ?? throw new ArgumentNullException(nameof(admissions));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _trustPolicy = trustPolicy ?? throw new ArgumentNullException(nameof(trustPolicy));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Resolves the exact actionable request/run binding before provider access, independently
    /// observes that run, downloads only its selected artifacts, evaluates workflow bytes against
    /// the immutable host-approved revision, and durably records the canonical packet candidate.
    /// No task state or HeadlessAi turn is changed.
    /// </summary>
    public async Task<ServerAppCiAiStagedProviderEvidence> StageAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        var resolvedAt = _timeProvider.GetUtcNow();
        var dispatch = _mappings.GetActionable(requestId, resolvedAt);
        var mapping = dispatch.Mapping.Validate();
        _trustPolicy.ValidateDispatch(
            mapping.Repository, mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha);
        var binding = dispatch.RunBinding
            ?? throw new InvalidOperationException("Provider evidence requires a persisted exact-run binding.");
        binding.ValidateAgainst(mapping);

        if (!string.Equals(mapping.WorkflowPath, _profile.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(mapping.JobName, _profile.RequiredJobName, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Persisted dispatch does not match the host-registered observer profile.");

        var providerRequest = new ServerAppCiAiProviderRunRequest(
            mapping.Repository,
            mapping.WorkflowPath,
            mapping.CandidateSha,
            binding.RunId,
            binding.RunAttempt,
            binding.Event,
            binding.CandidateRef,
            binding.WorkflowRef).Validate();

        var observation = await _provider.ObserveAsync(providerRequest, cancellationToken)
            .ConfigureAwait(false);
        var observedAt = _timeProvider.GetUtcNow();
        if (observation.ObservedAt == default || observation.ObservedAt > observedAt ||
            observation.ObservedAt < binding.BoundAt)
            throw new InvalidDataException("Provider observation timestamp is missing, predates the exact run binding, or lies in the future.");

        var archives = await _provider.DownloadObservedArtifactsAsync(
            providerRequest, observation, cancellationToken).ConfigureAwait(false);

        var workflowBytes = await _workflowReader.ReadAsync(
            mapping.Repository,
            mapping.WorkflowPath,
            binding.WorkflowRef,
            binding.WorkflowSha,
            mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha,
            cancellationToken).ConfigureAwait(false);

        if (!string.Equals(workflowBytes.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(workflowBytes.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.RunWorkflowRef, binding.WorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.RunWorkflowSha, binding.WorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(workflowBytes.ApprovedProtectedRef, mapping.TrustedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.ApprovedProtectedRevisionSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Workflow reader returned bytes that are not bound to the exact requested repository, path, run revision, and approved protected revision.");

        if (workflowBytes.AtRunRevision.IsEmpty || workflowBytes.AtApprovedRevision.IsEmpty)
            throw new InvalidDataException("Both independently fetched protected-workflow definitions are required.");

        var composition = ServerAppCiAiProviderEvidencePacketComposer.Compose(
            providerRequest,
            observation,
            archives,
            _profile,
            mapping.CandidateSha,
            mapping.CandidateRef,
            mapping.CandidateSha,
            mapping.TrustedWorkflowSha,
            mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha,
            workflowBytes.AtRunRevision,
            workflowBytes.AtApprovedRevision);

        if (!composition.WorkflowTrustDecision.IsTrusted)
            throw new UnauthorizedAccessException("Provider evidence references workflow content that does not match the host-approved protected revision.");

        // Re-resolve after network I/O so an expired/cancelled dispatch cannot be staged.
        var admittedAt = _timeProvider.GetUtcNow();
        if (admittedAt < observation.ObservedAt)
            throw new InvalidDataException("Admission time precedes the provider observation.");
        var currentDispatch = _mappings.GetActionable(requestId, admittedAt);
        if (currentDispatch != dispatch)
            throw new UnauthorizedAccessException("Persisted dispatch identity changed while provider evidence was being collected.");

        var admission = _admissions.Admit(providerRequest, composition.Packet, admittedAt);
        return new ServerAppCiAiStagedProviderEvidence(
            currentDispatch, providerRequest, observation, composition, admission);
    }
}
