using System.Security.Cryptography;
using System.Text;
using ServerApp.Authentication;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

/// <summary>
/// Review data reconstructed from the durable admission receipt. Packet bytes are parsed and
/// re-hashed from the persisted canonical JSON; workflow trust is freshly evaluated from the
/// host-supplied immutable-revision reader.
/// </summary>
public sealed record ServerAppCiAiEvidenceReviewItem(
    CiAiRequestTaskMappingSnapshot Dispatch,
    ServerAppCiAiEvidenceAdmissionReceipt Admission,
    CiWorkflowEvidencePacket Packet,
    CiWorkflowDefinitionTrustDecision WorkflowTrustDecision,
    ServerAppCiAiEvidenceApprovalReceipt? Approval);

public interface IServerAppCiAiExecutionEvidenceAcceptor
{
    CiAiWorkflowEvidenceAcceptanceOutcome Accept(
        CiAiRequestTaskMappingSnapshot dispatch,
        ReadOnlyMemory<byte> packetBytes,
        CiWorkflowDefinitionTrustDecision trustDecision,
        IEnumerable<CiWorkflowRequiredCheckBinding> expectedRequiredChecks,
        DateTimeOffset now);
}

/// <summary>
/// Adapter around the pinned FSM_Execution acceptance service. The adapter is called only
/// after the coordinator reloads and verifies a durable Approved receipt for the exact packet.
/// </summary>
public sealed class ServerAppCiAiExecutionEvidenceAcceptor : IServerAppCiAiExecutionEvidenceAcceptor
{
    private readonly ExecutionCiAiWorkflowEvidenceAcceptanceService _acceptance;

    public ServerAppCiAiExecutionEvidenceAcceptor(
        ExecutionCiAiWorkflowEvidenceAcceptanceService acceptance) =>
        _acceptance = acceptance ?? throw new ArgumentNullException(nameof(acceptance));

    public CiAiWorkflowEvidenceAcceptanceOutcome Accept(
        CiAiRequestTaskMappingSnapshot dispatch,
        ReadOnlyMemory<byte> packetBytes,
        CiWorkflowDefinitionTrustDecision trustDecision,
        IEnumerable<CiWorkflowRequiredCheckBinding> expectedRequiredChecks,
        DateTimeOffset now) =>
        _acceptance.Accept(dispatch, packetBytes, trustDecision, expectedRequiredChecks, now).Outcome;
}

/// <summary>
/// Human approval boundary for staged CiAi evidence. Review and decision methods enforce the
/// dedicated human OIDC profile, repository allowlist, and distinct read/decide scopes. Applying
/// evidence is a separate operation: it reloads the durable approval, revalidates the exact
/// packet and workflow trust, then invokes the pinned FSM_Execution acceptance service.
/// </summary>
public sealed class ServerAppCiAiEvidenceApprovalCoordinator
{
    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly JsonlServerAppCiAiEvidenceAdmissionLedger _admissions;
    private readonly JsonlServerAppCiAiEvidenceApprovalLedger _approvals;
    private readonly IServerAppCiAiWorkflowDefinitionReader _workflowReader;
    private readonly IServerAppCiAiExecutionEvidenceAcceptor _acceptor;
    private readonly CiWorkflowObserverProfile _profile;
    private readonly TimeProvider _timeProvider;
    private readonly ServerAppCiAiProviderTrustPolicy? _trustPolicy;
    private readonly CiWorkflowRequiredCheckBinding[] _requiredChecks;

    public ServerAppCiAiEvidenceApprovalCoordinator(
        JsonlCiAiRequestTaskMappingJournal mappings,
        JsonlServerAppCiAiEvidenceAdmissionLedger admissions,
        JsonlServerAppCiAiEvidenceApprovalLedger approvals,
        IServerAppCiAiWorkflowDefinitionReader workflowReader,
        IServerAppCiAiExecutionEvidenceAcceptor acceptor,
        CiWorkflowObserverProfile profile,
        TimeProvider? timeProvider = null,
        ServerAppCiAiProviderTrustPolicy? trustPolicy = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _admissions = admissions ?? throw new ArgumentNullException(nameof(admissions));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _workflowReader = workflowReader ?? throw new ArgumentNullException(nameof(workflowReader));
        _acceptor = acceptor ?? throw new ArgumentNullException(nameof(acceptor));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _trustPolicy = trustPolicy;
        _requiredChecks =
        [
            new CiWorkflowRequiredCheckBinding(_profile.RequiredJobKey, _profile.RequiredJobName)
        ];
    }

    public async Task<ServerAppCiAiEvidenceReviewItem> GetReviewAsync(
        string requestId,
        ServerAppOidcHumanIdentity human,
        ServerAppOidcSettings settings,
        CancellationToken cancellationToken = default)
    {
        var dispatch = ResolveDispatch(requestId);
        RequireHumanRead(human, dispatch.Mapping.Repository, settings);
        return await LoadReviewAsync(requestId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ServerAppCiAiEvidenceApprovalResult> RecordDecisionAsync(
        string requestId,
        string expectedPacketSha256,
        ServerAppOidcHumanIdentity human,
        ServerAppOidcSettings settings,
        ServerAppCiAiEvidenceApprovalDecision decision,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var dispatch = ResolveDispatch(requestId);
        RequireHumanDecision(human, dispatch.Mapping.Repository, settings);
        var review = await LoadReviewAsync(requestId, cancellationToken).ConfigureAwait(false);
        if (!FixedTimeSha256Equals(expectedPacketSha256, review.Admission.PacketSha256))
            throw new UnauthorizedAccessException("Human decision does not name the exact staged packet digest.");
        if (decision == ServerAppCiAiEvidenceApprovalDecision.Approved &&
            !review.WorkflowTrustDecision.IsTrusted)
            throw new UnauthorizedAccessException("Untrusted protected-workflow evidence cannot be approved.");

        return _approvals.RecordDecision(
            review.Dispatch,
            review.Admission,
            review.WorkflowTrustDecision,
            human.ProfileId.Value,
            decision,
            reason);
    }

    /// <summary>
    /// Applies only an already durable Approved decision. The same authorized human who
    /// recorded the decision must explicitly invoke this operation; retries are delegated to
    /// FSM_Execution's append-before-decision recovery semantics.
    /// </summary>
    public async Task<CiAiWorkflowEvidenceAcceptanceOutcome> ApplyApprovedAsync(
        string requestId,
        string expectedPacketSha256,
        ServerAppOidcHumanIdentity human,
        ServerAppOidcSettings settings,
        CancellationToken cancellationToken = default)
    {
        var dispatch = ResolveDispatch(requestId);
        RequireHumanDecision(human, dispatch.Mapping.Repository, settings);
        var review = await LoadReviewAsync(requestId, cancellationToken).ConfigureAwait(false);
        var mapping = review.Dispatch.Mapping;
        if (!FixedTimeSha256Equals(expectedPacketSha256, review.Admission.PacketSha256))
            throw new UnauthorizedAccessException("Apply request does not name the exact staged packet digest.");

        var approval = review.Approval
            ?? throw new UnauthorizedAccessException("No durable human approval exists for this request.");
        if (approval.Decision != ServerAppCiAiEvidenceApprovalDecision.Approved ||
            approval.ApproverProfileId != human.ProfileId.Value ||
            !string.Equals(approval.PacketSha256, review.Admission.PacketSha256, StringComparison.OrdinalIgnoreCase) ||
            !ApprovalMatchesDispatch(approval, review.Dispatch) ||
            !review.WorkflowTrustDecision.IsTrusted)
            throw new UnauthorizedAccessException("Durable approval does not authorize this exact evidence revision and approver.");

        var now = _timeProvider.GetUtcNow();
        var packetBytes = new UTF8Encoding(false, true).GetBytes(review.Admission.PacketJson);
        return _acceptor.Accept(
            review.Dispatch,
            packetBytes,
            review.WorkflowTrustDecision,
            _requiredChecks,
            now);
    }

    private CiAiRequestTaskMappingSnapshot ResolveDispatch(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var dispatch = _mappings.GetActionable(requestId, _timeProvider.GetUtcNow());
        _trustPolicy?.ValidateDispatch(
            dispatch.Mapping.Repository,
            dispatch.Mapping.TrustedWorkflowRef,
            dispatch.Mapping.TrustedWorkflowSha);
        return dispatch;
    }
    private async Task<ServerAppCiAiEvidenceReviewItem> LoadReviewAsync(
        string requestId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var now = _timeProvider.GetUtcNow();
        var dispatch = _mappings.GetActionable(requestId, now);
        var mapping = dispatch.Mapping.Validate();
        _trustPolicy?.ValidateDispatch(
            mapping.Repository, mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha);
        var binding = dispatch.RunBinding
            ?? throw new InvalidOperationException("Evidence review requires an exact persisted provider run binding.");
        binding.ValidateAgainst(mapping);

        if (!string.Equals(mapping.WorkflowPath, _profile.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(mapping.JobName, _profile.RequiredJobName, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Dispatch does not match the host-registered observer profile.");

        var admission = _admissions.Get(mapping.Repository, binding.RunId, binding.RunAttempt)
            ?? throw new KeyNotFoundException("No durable provider evidence packet exists for this exact run attempt.");
        if (admission.AdmittedAt < mapping.CreatedAt || admission.AdmittedAt > mapping.ExpiresAt ||
            admission.AdmittedAt > now)
            throw new InvalidOperationException("Staged provider evidence is outside the dispatch validity window.");

        var untrustedPacket = CiWorkflowEvidencePacket.FromJson(
            admission.PacketJson,
            mapping.Repository,
            binding.RunId,
            binding.RunAttempt,
            admission.PacketSha256,
            workflowDefinitionTrusted: false,
            expectedRequiredChecks: _requiredChecks);
        JsonlServerAppCiAiEvidenceApprovalLedger.ValidatePacketBinding(
            untrustedPacket, mapping, binding, admission);
        if (!string.Equals(untrustedPacket.ToJson(indented: false),
                admission.PacketJson, StringComparison.Ordinal))
            throw new InvalidDataException("Durable admission bytes are not the canonical V1 packet representation.");

        var workflowBytes = await _workflowReader.ReadAsync(
            mapping.Repository,
            mapping.WorkflowPath,
            binding.WorkflowRef,
            binding.WorkflowSha,
            mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha,
            cancellationToken).ConfigureAwait(false);
        ValidateWorkflowDefinitionIdentity(workflowBytes, mapping, binding);

        var trustDecision = new CiWorkflowDefinitionTrustPolicy(
            mapping.Repository,
            mapping.WorkflowPath,
            mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha).Evaluate(
                untrustedPacket.Provenance,
                workflowBytes.AtRunRevision,
                workflowBytes.AtApprovedRevision);

        var packet = CiWorkflowEvidencePacket.FromJson(
            admission.PacketJson,
            mapping.Repository,
            binding.RunId,
            binding.RunAttempt,
            admission.PacketSha256,
            trustDecision,
            expectedRequiredChecks: _requiredChecks);

        return new ServerAppCiAiEvidenceReviewItem(
            dispatch,
            admission,
            packet,
            trustDecision,
            _approvals.GetByRequestId(requestId));
    }

    private static void ValidateWorkflowDefinitionIdentity(
        ServerAppCiAiWorkflowDefinitionBytes workflowBytes,
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding)
    {
        if (!string.Equals(workflowBytes.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(workflowBytes.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.RunWorkflowRef, binding.WorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.RunWorkflowSha, binding.WorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(workflowBytes.ApprovedProtectedRef, mapping.TrustedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(workflowBytes.ApprovedProtectedRevisionSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            workflowBytes.AtRunRevision.IsEmpty || workflowBytes.AtApprovedRevision.IsEmpty)
            throw new UnauthorizedAccessException("Workflow reader did not return both definitions for the exact immutable run and approved revisions.");
    }

    private static void RequireHumanRead(
        ServerAppOidcHumanIdentity human,
        string repository,
        ServerAppOidcSettings settings)
    {
        ArgumentNullException.ThrowIfNull(human);
        ArgumentNullException.ThrowIfNull(settings);
        if (!ServerAppOidcHumanAuthorizationPolicy.CanRead(human, repository, settings))
            throw new UnauthorizedAccessException("Human evidence review requires the configured read scope, ProfileId, and repository allowlist.");
    }

    private static void RequireHumanDecision(
        ServerAppOidcHumanIdentity human,
        string repository,
        ServerAppOidcSettings settings)
    {
        RequireHumanRead(human, repository, settings);
        if (!ServerAppOidcHumanAuthorizationPolicy.CanDecide(human, repository, settings))
            throw new UnauthorizedAccessException("Human evidence decision requires the distinct decision scope and configured approver ProfileId.");
    }

    private static bool ApprovalMatchesDispatch(
        ServerAppCiAiEvidenceApprovalReceipt approval,
        CiAiRequestTaskMappingSnapshot dispatch)
    {
        var mapping = dispatch.Mapping;
        var binding = dispatch.RunBinding;
        return binding is not null &&
            approval.RequestId == mapping.RequestId &&
            approval.OperationId == mapping.OperationId &&
            approval.IdempotencyKey == mapping.IdempotencyKey &&
            approval.TaskId == mapping.TaskId &&
            approval.CorrelationId == mapping.CorrelationId &&
            string.Equals(approval.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) &&
            approval.CandidateRef == mapping.CandidateRef &&
            string.Equals(approval.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) &&
            approval.WorkflowPath == mapping.WorkflowPath &&
            approval.TrustedWorkflowRef == mapping.TrustedWorkflowRef &&
            string.Equals(approval.TrustedWorkflowSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) &&
            approval.RunId == binding.RunId &&
            approval.RunAttempt == binding.RunAttempt;
    }

    private static bool FixedTimeSha256Equals(string? left, string right)
    {
        if (left is not { Length: 64 } || right is not { Length: 64 } ||
            !left.All(Uri.IsHexDigit) || !right.All(Uri.IsHexDigit))
            return false;
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(left),
            Convert.FromHexString(right));
    }
}
