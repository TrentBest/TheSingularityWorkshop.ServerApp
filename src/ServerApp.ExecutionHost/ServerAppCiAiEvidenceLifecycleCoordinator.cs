using System.Security.Cryptography;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Converts an independently accepted current CiAi evidence packet into Execution's durable repair-attempt
/// record and applies the existing deterministic lifecycle policy. Test-result reports are
/// deliberately not accepted here: they remain diagnostic context only.
/// </summary>
/// <remarks>
/// The supplied attempt journal must be the same object instance used to construct
/// <see cref="PersistentWorkTaskCoordinator"/>. A second journal instance over the same path
/// would have a separate in-memory replay view and cannot safely participate in this composition.
/// </remarks>
public sealed class ServerAppCiAiEvidenceLifecycleCoordinator
{
    private readonly PersistentWorkTaskCoordinator _tasks;
    private readonly JsonlWorkTaskRepairAttemptJournal _attemptJournal;

    public ServerAppCiAiEvidenceLifecycleCoordinator(
        PersistentWorkTaskCoordinator tasks,
        JsonlWorkTaskRepairAttemptJournal attemptJournal)
    {
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        _attemptJournal = attemptJournal ?? throw new ArgumentNullException(nameof(attemptJournal));
    }

    internal bool IsBoundTo(PersistentWorkTaskCoordinator tasks) =>
        ReferenceEquals(_tasks, tasks);

    /// <summary>
    /// Applies only the producer-owned, host-revalidated current evidence packet. The exact packet digest,
    /// persisted dispatch mapping, current task lease, candidate, run attempt, and required-check
    /// identity are rebound before the attempt is appended and lifecycle policy is evaluated.
    /// </summary>
    public WorkTaskSnapshot ApplyAuthoritativeEvidence(
        string taskId,
        Guid leaseId,
        CiAiRequestTaskMappingSnapshot request,
        ExecutionAcceptedCiAiWorkflowEvidence acceptedEvidence,
        TimeSpan maximumDuration,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(acceptedEvidence);
        if (leaseId == Guid.Empty)
            throw new ArgumentException("A current task lease is required.", nameof(leaseId));
        if (now == default)
            throw new ArgumentException("Lifecycle decision time is required.", nameof(now));
        if (request.Cancelled)
            throw new InvalidOperationException("Cancelled dispatch intent cannot drive task lifecycle.");

        var mapping = request.Mapping.Validate();
        var runBinding = request.RunBinding
            ?? throw new InvalidOperationException("Authoritative workflow evidence requires a persisted exact-run binding.");
        runBinding.ValidateAgainst(mapping);

        var task = _tasks.GetSnapshot(taskId);
        if (!string.Equals(mapping.TaskId, taskId, StringComparison.Ordinal) ||
            !string.Equals(mapping.CorrelationId, task.Request.CorrelationId, StringComparison.Ordinal) ||
            !string.Equals(mapping.Repository, task.Request.Repository, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("CiAi dispatch mapping does not identify the exact Execution task.");
        if (task.Status is not (WorkTaskStatus.Validating or WorkTaskStatus.CodeRed))
            throw new InvalidOperationException("Authoritative CI evidence can be applied only while the task is validating or under CODE RED review.");
        if (task.Lease is not { } lease || lease.LeaseId != leaseId || lease.ExpiresAt <= now)
            throw new UnauthorizedAccessException("A current, unexpired task lease is required to apply CI evidence.");

        var packet = acceptedEvidence.Packet;
        if (!string.Equals(packet.Schema, CiWorkflowEvidencePacket.CurrentSchema, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(acceptedEvidence.PacketSha256) ||
            acceptedEvidence.PacketSha256.Length != 64 ||
            !acceptedEvidence.PacketSha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Accepted evidence is not a canonical current evidence packet with a valid exact-byte digest.");
        // The acceptance consumer supplies the digest of the exact retrieved bytes. Do not
        // recompute it from the rehydrated object: host trust re-evaluation can normalize
        // the in-memory representation without changing the immutable accepted-byte identity.
        var packetDigest = acceptedEvidence.PacketSha256.ToLowerInvariant();
        var expectedEventSha = runBinding.EventSha ?? mapping.TrustedEventSha ?? mapping.TrustedWorkflowSha;
        var expectedWorkflowRef = mapping.Repository + "/" + mapping.WorkflowPath + "@" + mapping.TrustedWorkflowRef;
        // These SHA fields intentionally identify different objects: Provenance.WorkflowSha is the
        // protected workflow-definition revision; ObservedRun.WorkflowSha is GitHub's run head SHA.
        // For workflow_dispatch that run head is the event commit, not the workflow-definition commit.
        if (!string.Equals(packet.Provenance.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.Provenance.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.WorkflowRef, expectedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.WorkflowSha, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.Provenance.EventName, runBinding.Event, StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.EventRef, runBinding.WorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(packet.Provenance.EventSha, expectedEventSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.CandidateRef, mapping.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(packet.CandidateSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.ObservedRun.Repository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.ObservedRun.WorkflowPath, mapping.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(packet.ObservedRun.WorkflowRef, mapping.TrustedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(packet.ObservedRun.WorkflowSha, expectedEventSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(packet.ObservedRun.Event, runBinding.Event, StringComparison.Ordinal) ||
            packet.ObservedRun.RunId != runBinding.RunId ||
            packet.ObservedRun.RunAttempt != runBinding.RunAttempt)
            throw new UnauthorizedAccessException("Accepted current-schema CiAi evidence does not match the persisted workflow, event, candidate, or exact run binding.");

        if (mapping.JobKey is null)
            throw new UnauthorizedAccessException("Persisted dispatch mapping has no host-registered required-check key.");

        // The producer's required-check observations are evidence, not authority. Recompute them
        // from the provider-observed jobs using the host's persisted dispatch registration.
        var expectedRequiredChecks = packet.WithRequiredChecks(new[]
        {
            new CiWorkflowRequiredCheckBinding(mapping.JobKey, mapping.JobName)
        }).RequiredChecks;
        if (packet.RequiredChecks.Count != expectedRequiredChecks.Count ||
            !packet.RequiredChecks.SequenceEqual(expectedRequiredChecks))
            throw new UnauthorizedAccessException("Accepted current-schema evidence required-check observations do not match the host-registered job binding.");

        var requiredPolicy = new CiRequiredJobPolicy(new[]
        {
            new CiRequiredJobDefinition(mapping.WorkflowPath, mapping.JobKey, mapping.JobName)
        });
        var requiredJobs = packet.ObservedRun.Jobs.Where(job =>
            job.RunId == runBinding.RunId &&
            job.RunAttempt == runBinding.RunAttempt &&
            string.Equals(job.Name, mapping.JobName, StringComparison.Ordinal)).ToArray();
        if (requiredJobs.Length != 1)
            throw new UnauthorizedAccessException("Accepted current-schema evidence does not contain exactly one provider-observed registered required job.");
        var requiredCheckStatus = requiredPolicy.Evaluate(packet, requiredJobs[0].JobId, mapping.JobKey);
        if (requiredCheckStatus == CiRequiredCheckStatus.NotRequired)
            throw new UnauthorizedAccessException("Accepted current-schema evidence does not identify the host-registered required-check policy.");

        // Actionability is derived only from the trusted provider-observed required-job result.
        // TRX/test-results remains diagnostic context and cannot authorize repair.
        var hasActionableDiagnostics = requiredCheckStatus == CiRequiredCheckStatus.Failed;
        var diagnosticsFingerprint = hasActionableDiagnostics
            ? ComputeRequiredCheckFailureFingerprint(packet, mapping.JobKey, requiredJobs[0])
            : null;

        var taskStartedAt = task.Events.Count > 0
            ? task.Events[0].OccurredAt
            : throw new InvalidOperationException("Task history has no durable start event.");
        var validationStartedAt = task.Events.LastOrDefault(item => item.Current == WorkTaskStatus.Validating)?.OccurredAt
            ?? throw new InvalidOperationException("Task history has no validation-start event for this attempt.");
        var observedAt = packet.ObservedRun.ObservedAt;
        if (observedAt < validationStartedAt || observedAt > now)
            throw new InvalidDataException("Provider evidence observation is outside the current validation window.");
        if (task.Attempt <= 0)
            throw new InvalidOperationException("Execution has not started a validation attempt for this task.");

        const string branchPrefix = "refs/heads/";
        if (!mapping.CandidateRef.StartsWith(branchPrefix, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Candidate ref is not a branch ref.");
        var candidateBranch = mapping.CandidateRef[branchPrefix.Length..];

        // These decision fields come only from the trusted current CiAi evidence packet. No test-results
        // report, model output, serialized notice boolean, or caller-supplied verdict is used.
        var attempt = new WorkTaskRepairAttempt(
            WorkTaskRepairAttempt.CurrentSchemaVersion,
            taskId,
            task.Request.CorrelationId,
            task.Request.Repository,
            candidateBranch,
            mapping.WorkflowPath,
            taskStartedAt,
            task.Attempt,
            packet.CandidateSha,
            packet.ObservedRun.RunId,
            packet.ObservedRun.RunAttempt,
            packetDigest,
            packet.EvidenceComplete,
            packet.IsSuccessful,
            hasActionableDiagnostics,
            diagnosticsFingerprint,
            validationStartedAt,
            observedAt)
        {
            EvidenceSchema = CiWorkflowEvidencePacket.CurrentSchema
        }.Validate();

        var append = _attemptJournal.Append(attempt);
        if (append is not (WorkTaskRepairAttemptAppendOutcome.Appended or WorkTaskRepairAttemptAppendOutcome.Duplicate))
            throw new InvalidDataException("Authoritative CI attempt could not be appended in order to the durable task evidence journal.");

        var expectation = new WorkTaskRepairEvidenceExpectation(
            taskId,
            task.Request.CorrelationId,
            task.Request.Repository,
            candidateBranch,
            mapping.WorkflowPath,
            mapping.CandidateSha,
            taskStartedAt,
            runBinding.RunId,
            runBinding.RunAttempt);

        return _tasks.ApplyRepairDecision(
            taskId, leaseId, attempt, expectation, maximumDuration, now);
    }

    private static string ComputeRequiredCheckFailureFingerprint(
        CiWorkflowEvidencePacket packet,
        string jobKey,
        CiWorkflowJobObservation job)
    {
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema = "serverapp.required-check-failure.v1",
            workflowPath = packet.Provenance.WorkflowPath,
            jobKey,
            jobName = job.Name,
            jobStatus = job.Status,
            jobConclusion = job.Conclusion,
            steps = job.Steps.Select(step => new
            {
                step.Number,
                step.Name,
                step.Status,
                step.Conclusion
            })
        });
        return Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant();
    }
}
