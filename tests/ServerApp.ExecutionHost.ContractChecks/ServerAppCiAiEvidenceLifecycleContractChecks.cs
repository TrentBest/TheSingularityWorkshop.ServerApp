using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using ServerApp.ExecutionHost;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

public class ServerAppUnexpectedCallProxy : DispatchProxy
{
    public int Calls { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Calls++;
        throw new InvalidOperationException("Unexpected collaborator invocation: " + targetMethod?.Name);
    }
}

internal static class ServerAppCiAiEvidenceLifecycleContractChecks
{
    private const string Repository = "owner/repo";
    private const string WorkflowPath = ".github/workflows/ci.yml";
    private const string JobKey = "fsm-api-proof";
    private const string JobName = "Build, execute, and capture state evidence";
    private const string WorkflowSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string EventSha = "dddddddddddddddddddddddddddddddddddddddd";
    private const string CandidateSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string CandidateRef = "refs/heads/feature/task-1";
    private const long RunId = 42;
    private const int RunAttempt = 1;
    private static readonly DateTimeOffset CreatedAt = DateTimeOffset.Parse("2026-11-27T10:00:00Z");
    private static readonly DateTimeOffset ValidationStartedAt = CreatedAt.AddMinutes(10);
    private static readonly DateTimeOffset ObservedAt = CreatedAt.AddMinutes(40);
    private static readonly DateTimeOffset DecisionAt = CreatedAt.AddMinutes(41);

    public static void Run()
    {
        RequestMappingJournalRequiresActiveExactRunBinding();
        RequestIdIngressRejectsBeforeAuthenticationOrArtifactProcessing();
        TrustedActionableFailureRequiresRepair();
        NonRequiredJobFailureDoesNotAuthorizeRepair();
        TrustedSuccessBecomesReviewReady();
        UntrustedFailureCannotAuthorizeRepair();
        MismatchedCandidateCannotChangeTaskState();
    }

    private static void RequestMappingJournalRequiresActiveExactRunBinding()
    {
        var root = Path.Combine(Path.GetTempPath(), "serverapp-ciai-mapping-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "mappings.jsonl");
        try
        {
            var journal = new JsonlCiAiRequestTaskMappingJournal(path);
            var request = CreateRequest("task-mapping", "correlation-task-mapping");
            Assert(journal.CreateDispatchIntent(request.Mapping) == CiAiRequestMappingAppendOutcome.Appended,
                "dispatch intent was not durably recorded before run binding");
            AssertThrows<InvalidOperationException>(() => journal.GetActionable(
                request.Mapping.RequestId, CreatedAt.AddMinutes(1)));
            AssertThrows<KeyNotFoundException>(() => journal.GetActionable(
                "unknown-request", CreatedAt.AddMinutes(1)));

            var binding = request.RunBinding!;
            Assert(journal.BindRun(request.Mapping.RequestId, binding, CreatedAt.AddMinutes(2)) ==
                CiAiRequestMappingAppendOutcome.Appended,
                "exact provider run was not bound to the persisted dispatch intent");

            var replayed = new JsonlCiAiRequestTaskMappingJournal(path);
            var actionable = replayed.GetActionable(request.Mapping.RequestId, CreatedAt.AddMinutes(3));
            Assert(actionable.RunBinding == binding && actionable.Mapping == request.Mapping,
                "replayed actionable mapping lost exact request or provider-run identity");
            AssertThrows<InvalidOperationException>(() => replayed.GetActionable(
                request.Mapping.RequestId, request.Mapping.ExpiresAt.AddTicks(1)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void RequestIdIngressRejectsBeforeAuthenticationOrArtifactProcessing()
    {
        var root = Path.Combine(Path.GetTempPath(), "serverapp-ciai-ingress-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var journal = new JsonlCiAiRequestTaskMappingJournal(Path.Combine(root, "mappings.jsonl"));
            var unbound = CreateRequest("task-ingress-unbound", "correlation-ingress-unbound");
            var expired = CreateRequest("task-ingress-expired", "correlation-ingress-expired");
            var cancelled = CreateRequest("task-ingress-cancelled", "correlation-ingress-cancelled");
            journal.CreateDispatchIntent(unbound.Mapping);
            journal.CreateDispatchIntent(expired.Mapping);
            journal.CreateDispatchIntent(cancelled.Mapping);
            journal.BindRun(expired.Mapping.RequestId, expired.RunBinding!, CreatedAt.AddMinutes(2));

            Assert(journal.CancelDispatchIntent(cancelled.Mapping.RequestId) ==
                CiAiRequestMappingAppendOutcome.Appended,
                "the production mapping journal did not durably cancel the dispatch intent");
            journal = new JsonlCiAiRequestTaskMappingJournal(Path.Combine(root, "mappings.jsonl"));

            var authenticator = new CountingAuthenticator();
            var transport = CreateUnexpectedProxy<ICiAiArtifactTransport>(out var transportCalls);
            var provider = CreateUnexpectedProxy<IExecutionCiAiProviderRunObserver>(out var providerCalls);
            var downloader = CreateUnexpectedProxy<IGitHubActionsArtifactArchiveDownloader>(out var downloadCalls);
            var workflowReader = CreateUnexpectedProxy<IGitHubActionsWorkflowDefinitionReader>(out var workflowCalls);
            var host = new ServerAppCiAiEvidenceHost(
                journal,
                new JsonlCiAiArtifactNoticeReceiptLedger(Path.Combine(root, "receipts.jsonl")),
                transport,
                "serverapp-test",
                provider,
                downloader,
                workflowReader,
                new JsonlCiAiWorkflowEvidencePacketStore(Path.Combine(root, "packets")),
                ServerAppCiAiEvidenceProfiles.ExecutionDefault);

            AssertThrows<KeyNotFoundException>(() => host.AcceptPublishedEvidenceAsync(
                "unknown-request", ReadOnlyMemory<byte>.Empty, authenticator, ObservedAt));
            AssertThrows<InvalidOperationException>(() => host.AcceptPublishedEvidenceAsync(
                unbound.Mapping.RequestId, ReadOnlyMemory<byte>.Empty, authenticator, ObservedAt));
            AssertThrows<InvalidOperationException>(() => host.AcceptPublishedEvidenceAsync(
                expired.Mapping.RequestId, ReadOnlyMemory<byte>.Empty, authenticator,
                expired.Mapping.ExpiresAt.AddTicks(1)));
            AssertThrows<InvalidOperationException>(() => host.AcceptPublishedEvidenceAsync(
                cancelled.Mapping.RequestId, ReadOnlyMemory<byte>.Empty, authenticator, ObservedAt));

            Assert(authenticator.Calls == 0,
                "unknown, unbound, or expired request reached request-scoped authentication");
            Assert(transportCalls.Calls == 0 && providerCalls.Calls == 0 &&
                downloadCalls.Calls == 0 && workflowCalls.Calls == 0,
                "rejected request reached artifact or provider processing");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class CountingAuthenticator : ICiAiArtifactNoticeAuthenticator
    {
        public int Calls { get; private set; }

        public ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("Authentication must not be reached for a rejected request ID.");
        }
    }

    private static T CreateUnexpectedProxy<T>(out ServerAppUnexpectedCallProxy tracker) where T : class
    {
        var proxy = DispatchProxy.Create<T, ServerAppUnexpectedCallProxy>();
        tracker = (ServerAppUnexpectedCallProxy)(object)proxy;
        return proxy;
    }

    private static void TrustedActionableFailureRequiresRepair()
    {
        var fixture = CreateTaskFixture("task-failure");
        try
        {
            var request = CreateRequest("task-failure", "correlation-task-failure");
            var accepted = Accept(CreatePacket(successful: false, workflowTrusted: true));
            var lifecycle = new ServerAppCiAiEvidenceLifecycleCoordinator(fixture.Tasks, fixture.Attempts);
            var result = lifecycle.ApplyAuthoritativeEvidence(
                "task-failure", fixture.LeaseId, request, accepted, TimeSpan.FromHours(4), DecisionAt);

            Assert(result.Status == WorkTaskStatus.RepairRequired,
                "trusted actionable initial failure did not produce RepairRequired");
            var attempt = fixture.Attempts.GetAttempts("task-failure").Single();
            Assert(attempt.EvidenceSchema == CiWorkflowEvidencePacket.CurrentSchema &&
                attempt.EvidencePayloadSha256 == accepted.PacketSha256 &&
                attempt.CandidateSha == CandidateSha &&
                attempt.CiRunId == RunId && attempt.CiRunAttempt == RunAttempt,
                "durable repair attempt lost exact current-schema packet, candidate, or run identity");
            Assert(result.Events[^1].EvidenceSchema == CiWorkflowEvidencePacket.CurrentSchema &&
                result.Events[^1].EvidencePayloadSha256 == accepted.PacketSha256,
                "lifecycle transition was not bound to the exact current-schema packet digest");
            Assert(attempt.HasActionableDiagnostics &&
                attempt.DiagnosticsFingerprint is { Length: 64 },
                "actionability was not derived into a stable fingerprint from the trusted required-job failure");
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }


    private static void NonRequiredJobFailureDoesNotAuthorizeRepair()
    {
        var fixture = CreateTaskFixture("task-optional-failure");
        try
        {
            var request = CreateRequest("task-optional-failure", "correlation-task-optional-failure");
            var accepted = Accept(CreatePacket(
                successful: true, workflowTrusted: true, includeOptionalFailure: true));
            var lifecycle = new ServerAppCiAiEvidenceLifecycleCoordinator(fixture.Tasks, fixture.Attempts);
            var result = lifecycle.ApplyAuthoritativeEvidence(
                "task-optional-failure", fixture.LeaseId, request, accepted, TimeSpan.FromHours(4), DecisionAt);

            Assert(result.Status == WorkTaskStatus.CodeRed,
                "an unrelated optional-job failure was incorrectly promoted into an autonomous repair");
            var attempt = fixture.Attempts.GetAttempts("task-optional-failure").Single();
            Assert(!attempt.HasActionableDiagnostics && attempt.DiagnosticsFingerprint is null,
                "optional-job failure was incorrectly classified as actionable required-check diagnostics");
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static void TrustedSuccessBecomesReviewReady()
    {
        var fixture = CreateTaskFixture("task-success");
        try
        {
            var request = CreateRequest("task-success", "correlation-task-success");
            var accepted = Accept(CreatePacket(successful: true, workflowTrusted: true));
            var lifecycle = new ServerAppCiAiEvidenceLifecycleCoordinator(fixture.Tasks, fixture.Attempts);
            var result = lifecycle.ApplyAuthoritativeEvidence(
                "task-success", fixture.LeaseId, request, accepted, TimeSpan.FromHours(4), DecisionAt);

            Assert(result.Status == WorkTaskStatus.ReviewReady,
                "trusted complete successful current-schema evidence did not produce ReviewReady");
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static void UntrustedFailureCannotAuthorizeRepair()
    {
        var fixture = CreateTaskFixture("task-untrusted");
        try
        {
            var request = CreateRequest("task-untrusted", "correlation-task-untrusted");
            var accepted = Accept(CreatePacket(successful: false, workflowTrusted: false));
            var lifecycle = new ServerAppCiAiEvidenceLifecycleCoordinator(fixture.Tasks, fixture.Attempts);
            var result = lifecycle.ApplyAuthoritativeEvidence(
                "task-untrusted", fixture.LeaseId, request, accepted, TimeSpan.FromHours(4), DecisionAt);

            Assert(result.Status == WorkTaskStatus.CodeRed,
                "untrusted workflow failure was allowed to authorize an autonomous repair");
            Assert(!fixture.Attempts.GetAttempts("task-untrusted").Single().HasActionableDiagnostics,
                "untrusted packet was incorrectly persisted as actionable diagnostics");
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static void MismatchedCandidateCannotChangeTaskState()
    {
        var fixture = CreateTaskFixture("task-mismatch");
        try
        {
            var request = CreateRequest("task-mismatch", "correlation-task-mismatch",
                candidateSha: "cccccccccccccccccccccccccccccccccccccccc");
            var accepted = Accept(CreatePacket(successful: false, workflowTrusted: true));
            var lifecycle = new ServerAppCiAiEvidenceLifecycleCoordinator(fixture.Tasks, fixture.Attempts);
            AssertThrows<UnauthorizedAccessException>(() => lifecycle.ApplyAuthoritativeEvidence(
                "task-mismatch", fixture.LeaseId, request, accepted, TimeSpan.FromHours(4), DecisionAt));
            Assert(fixture.Tasks.GetSnapshot("task-mismatch").Status == WorkTaskStatus.Validating &&
                fixture.Attempts.GetAttempts("task-mismatch").Count == 0,
                "mismatched candidate evidence created a task transition or repair-attempt record");
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static ExecutionAcceptedCiAiWorkflowEvidence Accept(CiWorkflowEvidencePacket packet)
    {
        var exactBytes = Encoding.UTF8.GetBytes(packet.ToJson());
        var digest = Convert.ToHexString(SHA256.HashData(exactBytes)).ToLowerInvariant();
        return new ExecutionAcceptedCiAiWorkflowEvidence(packet, digest);
    }

    private static CiAiRequestTaskMappingSnapshot CreateRequest(
        string taskId,
        string correlationId,
        string candidateSha = CandidateSha)
    {
        var mapping = new CiAiRequestTaskMapping(
            1, "request-" + taskId, "operation-" + taskId, "idempotency-" + taskId,
            taskId, correlationId, Repository, CandidateRef, candidateSha, WorkflowPath,
            "refs/heads/development", WorkflowSha, JobName,
            "Resolve candidate", "Verify candidate checkout", "ciai-production",
            "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", CreatedAt, CreatedAt.AddHours(2), TrustedEventSha: EventSha)
        {
            JobKey = JobKey,
            SourceArtifactName = "ciai-test-results-1"
        }.Validate();
        var binding = new CiAiDispatchRunBinding(
            RunId, RunAttempt, Repository, WorkflowPath, "refs/heads/development",
            WorkflowSha, CandidateRef, candidateSha, "workflow_dispatch",
            CreatedAt.AddMinutes(1), EventSha: EventSha);
        return new CiAiRequestTaskMappingSnapshot(mapping, binding, Cancelled: false);
    }

    private static CiWorkflowEvidencePacket CreatePacket(
        bool successful, bool workflowTrusted, bool includeOptionalFailure = false)
    {
        var json = """
        {
          "schema": "__SCHEMA__",
          "repository": "owner/repo",
          "runId": 42,
          "runAttempt": 1,
          "workflow": {
            "ref": "owner/repo/.github/workflows/ci.yml@refs/heads/development",
            "sha": "__WORKFLOW_SHA__"
          },
          "event": {
            "name": "workflow_dispatch",
            "ref": "refs/heads/development",
            "sha": "__EVENT_SHA__",
            "pullRequest": null
          },
          "checkout": {
            "ref": "refs/heads/feature/task-1",
            "sha": "__CANDIDATE_SHA__"
          }
        }
        """;
        json = json.Replace("__SCHEMA__", CiWorkflowProvenanceRecord.CurrentSchema, StringComparison.Ordinal)
            .Replace("__WORKFLOW_SHA__", WorkflowSha, StringComparison.Ordinal)
            .Replace("__EVENT_SHA__", EventSha, StringComparison.Ordinal)
            .Replace("__CANDIDATE_SHA__", CandidateSha, StringComparison.Ordinal);
        var provenanceBytes = Encoding.UTF8.GetBytes(json);
        var provenance = CiWorkflowProvenanceRecord.ParseAndValidate(
            provenanceBytes, Repository, RunId, RunAttempt,
            Convert.ToHexString(SHA256.HashData(provenanceBytes)));

        var outcome = successful ? "success" : "failure";
        var steps = Array.AsReadOnly(new[]
        {
            new CiWorkflowStepObservation(1, "Resolve candidate", "completed", "success", ObservedAt.ToString("O")),
            new CiWorkflowStepObservation(2, "Verify candidate checkout", "completed", "success", ObservedAt.ToString("O"))
        });
        var job = new CiWorkflowJobObservation(
            100, RunId, RunAttempt, JobName, "completed", outcome,
            new Uri($"https://github.com/{Repository}/actions/runs/{RunId}/job/100"), steps)
        {
            StartedAt = ValidationStartedAt,
            CompletedAt = ObservedAt.AddMinutes(-1)
        };
        var jobs = new List<CiWorkflowJobObservation> { job };
        if (includeOptionalFailure)
        {
            var optionalSteps = Array.AsReadOnly(new[]
            {
                new CiWorkflowStepObservation(1, "Optional diagnostics", "completed", "failure", ObservedAt.ToString("O"))
            });
            jobs.Add(new CiWorkflowJobObservation(
                101, RunId, RunAttempt, "Optional diagnostics", "completed", "failure",
                new Uri($"https://github.com/{Repository}/actions/runs/{RunId}/job/101"), optionalSteps)
            {
                StartedAt = ValidationStartedAt,
                CompletedAt = ObservedAt.AddMinutes(-1)
            });
        }
        var checkout = new CiWorkflowCandidateCheckoutEvidence(
            CandidateRef, CandidateSha, JobName, "Resolve candidate", "Verify candidate checkout");
        var observed = new CiWorkflowRunEvidenceObservation(
            Repository, WorkflowPath, RunId, RunAttempt,
            "refs/heads/development", WorkflowSha, "workflow_dispatch", "CI",
            CiRunStatus.Completed,
            successful && !includeOptionalFailure ? CiRunConclusion.Success : CiRunConclusion.Failure,
            new Uri($"https://github.com/{Repository}/actions/runs/{RunId}"),
            ObservedAt, Array.AsReadOnly(jobs.ToArray()), true, true,
            candidateCheckoutEvidence: checkout);
        return CiWorkflowEvidencePacket.FromValidatedProvenance(
            observed, provenance, workflowDefinitionTrusted: workflowTrusted,
            candidateCheckoutEvidence: checkout).WithRequiredChecks(
                new[] { new CiWorkflowRequiredCheckBinding(JobKey, JobName) });
    }

    private static TaskFixture CreateTaskFixture(string taskId)
    {
        var root = Path.Combine(Path.GetTempPath(), "serverapp-ciai-lifecycle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var attempts = new JsonlWorkTaskRepairAttemptJournal(Path.Combine(root, "attempts.jsonl"));
        var tasks = new PersistentWorkTaskCoordinator(
            new JsonlWorkTaskStore(Path.Combine(root, "tasks.jsonl")), attempts);
        tasks.Submit(new WorkTaskRequest(
            1, taskId, "correlation-" + taskId, Repository, 10,
            "https://github.com/owner/repo/issues/10",
            "cccccccccccccccccccccccccccccccccccccccc",
            new[] { "src" }, 3));
        var claimed = tasks.Claim(taskId, "agent-1", TimeSpan.FromHours(1), CreatedAt);
        var leaseId = claimed.Lease!.LeaseId;
        tasks.Transition(taskId, leaseId, WorkTaskStatus.Investigating, CreatedAt.AddMinutes(2), "Investigate task.");
        tasks.Transition(taskId, leaseId, WorkTaskStatus.Implementing, CreatedAt.AddMinutes(5), "Candidate prepared.");
        tasks.Transition(taskId, leaseId, WorkTaskStatus.Validating, ValidationStartedAt, "Validate exact candidate.");
        return new TaskFixture(root, tasks, attempts, leaseId);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException("Expected " + typeof(TException).Name + ".");
    }

    private sealed record TaskFixture(
        string Root,
        PersistentWorkTaskCoordinator Tasks,
        JsonlWorkTaskRepairAttemptJournal Attempts,
        Guid LeaseId);
}
