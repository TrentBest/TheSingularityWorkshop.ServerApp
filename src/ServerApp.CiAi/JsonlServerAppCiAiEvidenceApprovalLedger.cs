using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

public enum ServerAppCiAiEvidenceApprovalDecision
{
    Approved = 1,
    Rejected = 2
}

public enum ServerAppCiAiEvidenceApprovalDisposition
{
    Recorded = 0,
    Duplicate = 1,
    Conflict = 2
}

/// <summary>
/// Immutable human decision bound to one exact staged V1 packet and one persisted dispatch/run.
/// The approver ProfileId is resolved by the authenticated human OIDC boundary before this
/// ledger is called; this file is persistence, not an authentication mechanism.
/// </summary>
public sealed record ServerAppCiAiEvidenceApprovalReceipt(
    int SchemaVersion,
    string RequestId,
    string OperationId,
    string IdempotencyKey,
    string TaskId,
    string CorrelationId,
    string Repository,
    string CandidateRef,
    string CandidateSha,
    string WorkflowPath,
    string TrustedWorkflowRef,
    string TrustedWorkflowSha,
    long RunId,
    int RunAttempt,
    string PacketSha256,
    Guid ApproverProfileId,
    ServerAppCiAiEvidenceApprovalDecision Decision,
    DateTimeOffset DecidedAt,
    string? Reason);

public sealed record ServerAppCiAiEvidenceApprovalResult(
    ServerAppCiAiEvidenceApprovalDisposition Disposition,
    ServerAppCiAiEvidenceApprovalReceipt Receipt);

/// <summary>
/// Append-only, cross-process human-decision ledger. A request can receive one immutable
/// decision only; exact retries return the original receipt, while a changed actor, decision,
/// reason, dispatch identity, policy revision, or packet digest conflicts. This ledger does
/// not invoke FSM_Execution and cannot itself transition a task.
/// </summary>
public sealed class JsonlServerAppCiAiEvidenceApprovalLedger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _lockPath;
    private readonly CiWorkflowObserverProfile _profile;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, ServerAppCiAiEvidenceApprovalReceipt> _receipts =
        new(StringComparer.Ordinal);

    public JsonlServerAppCiAiEvidenceApprovalLedger(
        string path,
        CiWorkflowObserverProfile profile,
        TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _lockPath = _path + ".lock";
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _timeProvider = timeProvider ?? TimeProvider.System;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
        }
    }

    public ServerAppCiAiEvidenceApprovalResult RecordDecision(
        CiAiRequestTaskMappingSnapshot dispatch,
        ServerAppCiAiEvidenceAdmissionReceipt admission,
        CiWorkflowDefinitionTrustDecision trustDecision,
        Guid approverProfileId,
        ServerAppCiAiEvidenceApprovalDecision decision,
        string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(admission);
        ArgumentNullException.ThrowIfNull(trustDecision);
        if (approverProfileId == Guid.Empty)
            throw new ArgumentException("A resolved non-empty approver ProfileId is required.", nameof(approverProfileId));
        if (decision is not (ServerAppCiAiEvidenceApprovalDecision.Approved or
            ServerAppCiAiEvidenceApprovalDecision.Rejected))
            throw new ArgumentOutOfRangeException(nameof(decision));
        if (reason is { Length: > 1000 } || reason?.Any(char.IsControl) == true)
            throw new ArgumentException("Approval reason must be at most 1000 characters and contain no control characters.", nameof(reason));
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason;

        var now = _timeProvider.GetUtcNow();
        var mapping = dispatch.Mapping.Validate();
        var binding = dispatch.RunBinding
            ?? throw new InvalidOperationException("A human decision requires the exact persisted provider run binding.");
        binding.ValidateAgainst(mapping);
        if (dispatch.Cancelled || now < mapping.CreatedAt || now > mapping.ExpiresAt ||
            admission.AdmittedAt < mapping.CreatedAt || admission.AdmittedAt > mapping.ExpiresAt ||
            admission.AdmittedAt > now)
            throw new InvalidOperationException("The dispatch or staged evidence is cancelled, expired, or outside its valid time window.");

        if (!string.Equals(admission.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            admission.RunId != binding.RunId || admission.RunAttempt != binding.RunAttempt)
            throw new UnauthorizedAccessException("Staged evidence receipt does not match the exact persisted dispatch/run binding.");

        var requiredChecks = new[]
        {
            new CiWorkflowRequiredCheckBinding(_profile.RequiredJobKey, _profile.RequiredJobName)
        };
        var packet = CiWorkflowEvidencePacket.FromJson(
            admission.PacketJson,
            mapping.Repository,
            binding.RunId,
            binding.RunAttempt,
            admission.PacketSha256,
            workflowDefinitionTrusted: false,
            expectedRequiredChecks: requiredChecks);

        ValidatePacketBinding(packet, mapping, binding, admission);
        if (!trustDecision.IsFor(packet.Provenance) ||
            !string.Equals(trustDecision.ApprovedProtectedRef, mapping.TrustedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(trustDecision.ApprovedProtectedRevisionSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            (decision == ServerAppCiAiEvidenceApprovalDecision.Approved && !trustDecision.IsTrusted))
            throw new UnauthorizedAccessException("Human approval requires a trusted workflow decision for this exact staged packet and protected revision.");

        var receipt = new ServerAppCiAiEvidenceApprovalReceipt(
            1,
            mapping.RequestId,
            mapping.OperationId,
            mapping.IdempotencyKey,
            mapping.TaskId,
            mapping.CorrelationId,
            mapping.Repository,
            mapping.CandidateRef,
            mapping.CandidateSha,
            mapping.WorkflowPath,
            mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha,
            binding.RunId,
            binding.RunAttempt,
            admission.PacketSha256.ToLowerInvariant(),
            approverProfileId,
            decision,
            now,
            reason);

        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            if (_receipts.TryGetValue(mapping.RequestId, out var existing))
            {
                var same = SameDecision(existing, receipt);
                return new ServerAppCiAiEvidenceApprovalResult(
                    same ? ServerAppCiAiEvidenceApprovalDisposition.Duplicate :
                        ServerAppCiAiEvidenceApprovalDisposition.Conflict,
                    existing);
            }

            Append(receipt);
            return new ServerAppCiAiEvidenceApprovalResult(
                ServerAppCiAiEvidenceApprovalDisposition.Recorded, receipt);
        }
    }

    public ServerAppCiAiEvidenceApprovalReceipt? GetByRequestId(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            return _receipts.GetValueOrDefault(requestId);
        }
    }

    public IReadOnlyList<ServerAppCiAiEvidenceApprovalReceipt> GetAll()
    {
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            return _receipts.Values.OrderBy(item => item.RequestId, StringComparer.Ordinal).ToArray();
        }
    }

    internal static void ValidatePacketBinding(
        CiWorkflowEvidencePacket packet,
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding binding,
        ServerAppCiAiEvidenceAdmissionReceipt admission)
    {
        var provenance = packet.Provenance;
        var expectedWorkflowRef = mapping.Repository + "/" + mapping.WorkflowPath + "@" + mapping.TrustedWorkflowRef;
        if (!packet.EvidenceComplete ||
            !string.Equals(packet.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            packet.RunId != binding.RunId || packet.RunAttempt != binding.RunAttempt ||
            !string.Equals(packet.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(packet.CandidateRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(packet.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.ObservedRun.WorkflowRef, binding.WorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(packet.ObservedRun.WorkflowSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.ObservedRun.Event, binding.Event, StringComparison.Ordinal) ||
            !string.Equals(provenance.WorkflowRef, expectedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(provenance.WorkflowSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(provenance.EventName, binding.Event, StringComparison.Ordinal) ||
            !string.Equals(provenance.EventRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(provenance.EventSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(provenance.CheckoutRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(provenance.CheckoutSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            packet.ObservedRun.ObservedAt < binding.BoundAt ||
            packet.ObservedRun.ObservedAt > admission.AdmittedAt)
            throw new UnauthorizedAccessException("Canonical V1 packet does not match the exact request/task/candidate/run/workflow binding.");
    }

    private static bool SameDecision(
        ServerAppCiAiEvidenceApprovalReceipt left,
        ServerAppCiAiEvidenceApprovalReceipt right) =>
        left.SchemaVersion == right.SchemaVersion &&
        left.RequestId == right.RequestId &&
        left.OperationId == right.OperationId &&
        left.IdempotencyKey == right.IdempotencyKey &&
        left.TaskId == right.TaskId &&
        left.CorrelationId == right.CorrelationId &&
        string.Equals(left.Repository, right.Repository, StringComparison.OrdinalIgnoreCase) &&
        left.CandidateRef == right.CandidateRef &&
        string.Equals(left.CandidateSha, right.CandidateSha, StringComparison.OrdinalIgnoreCase) &&
        left.WorkflowPath == right.WorkflowPath &&
        left.TrustedWorkflowRef == right.TrustedWorkflowRef &&
        string.Equals(left.TrustedWorkflowSha, right.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) &&
        left.RunId == right.RunId &&
        left.RunAttempt == right.RunAttempt &&
        string.Equals(left.PacketSha256, right.PacketSha256, StringComparison.OrdinalIgnoreCase) &&
        left.ApproverProfileId == right.ApproverProfileId &&
        left.Decision == right.Decision &&
        string.Equals(left.Reason, right.Reason, StringComparison.Ordinal);

    private void Append(ServerAppCiAiEvidenceApprovalReceipt receipt)
    {
        var json = JsonSerializer.Serialize(receipt, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
        _receipts.Add(receipt.RequestId, receipt);
    }

    private FileStream AcquireInterprocessLock()
    {
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(10);
            }
        }
    }

    private void Replay()
    {
        _receipts.Clear();
        if (!File.Exists(_path))
            return;

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("CiAi evidence approval journal has an incomplete final record.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            try
            {
                var receipt = JsonSerializer.Deserialize<ServerAppCiAiEvidenceApprovalReceipt>(line, JsonOptions)
                    ?? throw new InvalidDataException("Null CiAi evidence approval receipt.");
                ValidateReceipt(receipt);
                if (!_receipts.TryAdd(receipt.RequestId, receipt))
                    throw new InvalidDataException("CiAi evidence approval history contains more than one decision for a request.");
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException($"CiAi evidence approval journal record {lineNumber} is invalid.", exception);
            }
        }
    }

    private static void ValidateReceipt(ServerAppCiAiEvidenceApprovalReceipt receipt)
    {
        var mappingParts = receipt.Repository.Split('/');
        var candidateParts = receipt.CandidateRef.Split('/');
        if (receipt.SchemaVersion != 1 ||
            string.IsNullOrWhiteSpace(receipt.RequestId) || receipt.RequestId.Length > 256 ||
            string.IsNullOrWhiteSpace(receipt.OperationId) || receipt.OperationId.Length > 256 ||
            string.IsNullOrWhiteSpace(receipt.IdempotencyKey) || receipt.IdempotencyKey.Length > 256 ||
            string.IsNullOrWhiteSpace(receipt.TaskId) || receipt.TaskId.Length > 256 ||
            string.IsNullOrWhiteSpace(receipt.CorrelationId) || receipt.CorrelationId.Length > 256 ||
            mappingParts.Length != 2 || mappingParts.Any(part => string.IsNullOrWhiteSpace(part) || part.Length > 100) ||
            candidateParts.Length < 3 || !receipt.CandidateRef.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            receipt.CandidateRef is "refs/heads/master" or "refs/heads/development" ||
            receipt.CandidateSha is not { Length: 40 } || !receipt.CandidateSha.All(Uri.IsHexDigit) ||
            string.IsNullOrWhiteSpace(receipt.WorkflowPath) ||
            !receipt.WorkflowPath.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            !(receipt.WorkflowPath.EndsWith(".yml", StringComparison.Ordinal) || receipt.WorkflowPath.EndsWith(".yaml", StringComparison.Ordinal)) ||
            receipt.TrustedWorkflowRef != "refs/heads/development" ||
            receipt.TrustedWorkflowSha is not { Length: 40 } || !receipt.TrustedWorkflowSha.All(Uri.IsHexDigit) ||
            receipt.RunId <= 0 || receipt.RunAttempt <= 0 ||
            receipt.PacketSha256 is not { Length: 64 } || !receipt.PacketSha256.All(Uri.IsHexDigit) ||
            receipt.ApproverProfileId == Guid.Empty ||
            receipt.Decision is not (ServerAppCiAiEvidenceApprovalDecision.Approved or ServerAppCiAiEvidenceApprovalDecision.Rejected) ||
            receipt.DecidedAt == default ||
            receipt.Reason is { Length: > 1000 } || receipt.Reason?.Any(char.IsControl) == true)
            throw new ArgumentException("CiAi evidence approval receipt identity is invalid.");
    }
}
