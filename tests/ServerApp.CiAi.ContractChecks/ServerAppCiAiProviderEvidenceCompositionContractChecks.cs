using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ServerApp.Authentication;
using ServerApp.FileStore;
using TheSingularityWorkshop.Profiles;
using ServerApp.CiAi;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

public static class ServerAppCiAiProviderEvidenceCompositionContractChecks
{
    public static async Task ComposesTrustedV1Packet()
    {
        using var fixture = await TestFixture.CreateAsync();
        var result = ServerAppCiAiProviderEvidencePacketComposer.Compose(
            fixture.Request,
            fixture.Observation,
            fixture.Archives,
            fixture.Profile,
            fixture.EventSha,
            fixture.CheckoutRef,
            fixture.CheckoutSha,
            fixture.WorkflowSha,
            "refs/heads/master",
            new string('e', 40),
            fixture.WorkflowBytes,
            fixture.WorkflowBytes);

        if (!result.WorkflowTrustDecision.IsTrusted ||
            !result.WorkflowTrustDecision.IsFor(result.ProvenanceEvidence.Provenance) ||
            result.Packet.WorkflowDefinitionTrusted != true ||
            !result.Packet.IsSuccessful ||
            result.Packet.RequiredChecks.Count != 1 ||
            result.Packet.RequiredChecks[0].Key != fixture.Profile.RequiredJobKey ||
            !result.TestResultsEvidence.IsSuccessful ||
            result.TestResultsEvidence.Total != 2 ||
            result.TestResultsEvidence.Passed != 2)
            throw new InvalidOperationException("Exact provider provenance and matching protected workflow did not produce a successful required-check V1 packet.");
    }

    public static async Task WorkflowContentMismatchRemainsUntrusted()
    {
        using var fixture = await TestFixture.CreateAsync();
        var result = ServerAppCiAiProviderEvidencePacketComposer.Compose(
            fixture.Request,
            fixture.Observation,
            fixture.Archives,
            fixture.Profile,
            fixture.EventSha,
            fixture.CheckoutRef,
            fixture.CheckoutSha,
            fixture.WorkflowSha,
            "refs/heads/master",
            new string('e', 40),
            fixture.WorkflowBytes,
            Encoding.UTF8.GetBytes("different protected workflow bytes"));

        if (result.WorkflowTrustDecision.IsTrusted ||
            result.Packet.WorkflowDefinitionTrusted ||
            result.Packet.IsSuccessful)
            throw new InvalidOperationException("A workflow-content mismatch was treated as trusted evidence.");
    }

    public static async Task RejectsMismatchedProviderEventRef()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var mismatchedRun = fixture.Observation.Run with { EventRef = "refs/heads/attacker-controlled" };
        var mismatchedObservation = fixture.Observation with { Run = mismatchedRun };
        var rejected = false;
        try
        {
            ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request,
                mismatchedObservation,
                fixture.Archives,
                fixture.Profile,
                fixture.EventSha,
                fixture.CheckoutRef,
                fixture.CheckoutSha,
                fixture.WorkflowSha,
                "refs/heads/master",
                new string('e', 40),
                fixture.WorkflowBytes,
                fixture.WorkflowBytes);
        }
        catch (UnauthorizedAccessException)
        {
            rejected = true;
        }

        if (!rejected)
            throw new InvalidOperationException("Provider event ref differing from the durable dispatch candidate was accepted.");
    }

    public static async Task RejectsMismatchedPullRequestIdentity()
    {
        using var fixture = await TestFixture.CreateAsync(pullRequest: true);
        var wrongPullRequest = new CiProviderPullRequestObservation(
            7, "feature/candidate", new string('f', 40), "development", fixture.PullRequestBaseSha);
        var rejected = false;
        try
        {
            ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request,
                fixture.Observation,
                fixture.Archives,
                fixture.Profile,
                fixture.EventSha,
                fixture.CheckoutRef,
                fixture.CheckoutSha,
                fixture.WorkflowSha,
                "refs/heads/master",
                new string('e', 40),
                fixture.WorkflowBytes,
                fixture.WorkflowBytes,
                expectedPullRequest: wrongPullRequest,
                pullRequestIdentity: fixture.PullRequestIdentity);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }

        if (!rejected)
            throw new InvalidOperationException("A mismatched pull-request head identity was accepted for packet composition.");
    }

    public static async Task RejectsFailedTestResults()
    {
        using var fixture = await TestFixture.CreateAsync(failedTestResults: true);
        var rejected = false;
        try
        {
            ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request,
                fixture.Observation,
                fixture.Archives,
                fixture.Profile,
                fixture.EventSha,
                fixture.CheckoutRef,
                fixture.CheckoutSha,
                fixture.WorkflowSha,
                "refs/heads/master",
                new string('e', 40),
                fixture.WorkflowBytes,
                fixture.WorkflowBytes);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }

        if (!rejected)
            throw new InvalidOperationException("A TRX report containing a failed test was accepted for packet composition.");
    }

    public static async Task RejectsMalformedProvenanceArchive()
    {
        using var fixture = await TestFixture.CreateAsync(malformedProvenanceArchive: true);
        var rejected = false;
        try
        {
            ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request,
                fixture.Observation,
                fixture.Archives,
                fixture.Profile,
                fixture.EventSha,
                fixture.CheckoutRef,
                fixture.CheckoutSha,
                fixture.WorkflowSha,
                "refs/heads/master",
                new string('e', 40),
                fixture.WorkflowBytes,
                fixture.WorkflowBytes);
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }

        if (!rejected)
            throw new InvalidOperationException("Malformed provenance ZIP was accepted for packet composition.");
    }

    public static async Task DurableAdmissionIsIdempotentAndReplaySafe()
    {
        using var fixture = await TestFixture.CreateAsync();
        var composition = ServerAppCiAiProviderEvidencePacketComposer.Compose(
            fixture.Request, fixture.Observation, fixture.Archives, fixture.Profile,
            fixture.EventSha, fixture.CheckoutRef, fixture.CheckoutSha, fixture.WorkflowSha,
            "refs/heads/master", new string('e', 40), fixture.WorkflowBytes, fixture.WorkflowBytes);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-admission-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "admissions.jsonl");
        try
        {
            var ledger = new JsonlServerAppCiAiEvidenceAdmissionLedger(path);
            var first = ledger.Admit(fixture.Request, composition.Packet, DateTimeOffset.UtcNow);
            var retry = ledger.Admit(fixture.Request, composition.Packet, DateTimeOffset.UtcNow.AddSeconds(1));
            if (first.Disposition != ServerAppCiAiEvidenceAdmissionDisposition.Accepted ||
                retry.Disposition != ServerAppCiAiEvidenceAdmissionDisposition.Duplicate ||
                first.Receipt != retry.Receipt || ledger.GetAll().Count != 1)
                throw new InvalidOperationException("Exact evidence packet retry did not return the original durable admission receipt.");

            var restarted = new JsonlServerAppCiAiEvidenceAdmissionLedger(path);
            if (restarted.GetAll().Count != 1 ||
                restarted.GetAll()[0].PacketSha256 != first.Receipt.PacketSha256)
                throw new InvalidOperationException("Evidence admission did not survive ledger reconstruction.");

            var changedObservation = fixture.Observation with
            {
                ObservedAt = fixture.Observation.ObservedAt.AddSeconds(1)
            };
            var changedPacket = ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request, changedObservation, fixture.Archives, fixture.Profile,
                fixture.EventSha, fixture.CheckoutRef, fixture.CheckoutSha, fixture.WorkflowSha,
                "refs/heads/master", new string('e', 40), fixture.WorkflowBytes, fixture.WorkflowBytes).Packet;
            var conflict = restarted.Admit(fixture.Request, changedPacket, DateTimeOffset.UtcNow.AddSeconds(2));
            if (conflict.Disposition != ServerAppCiAiEvidenceAdmissionDisposition.Conflict ||
                restarted.GetAll().Count != 1)
                throw new InvalidOperationException("Changed packet bytes reused an admitted run-attempt identity.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    public static async Task StagesProviderEvidenceFromExactPersistedRun()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-provider-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, mapping) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var ledger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, ledger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));

            var first = await staging.StageAsync(mapping.RequestId);
            var retry = await staging.StageAsync(mapping.RequestId);

            if (first.Admission.Disposition != ServerAppCiAiEvidenceAdmissionDisposition.Accepted ||
                retry.Admission.Disposition != ServerAppCiAiEvidenceAdmissionDisposition.Duplicate ||
                first.Admission.Receipt.PacketSha256 != retry.Admission.Receipt.PacketSha256 ||
                first.Dispatch.Mapping != mapping ||
                first.ProviderRequest.RunId != fixture.Request.RunId ||
                first.ProviderRequest.RunAttempt != fixture.Request.RunAttempt ||
                first.ProviderRequest.ProviderHeadSha != mapping.CandidateSha ||
                first.ProviderRequest.EventRef != mapping.CandidateRef ||
                first.ProviderRequest.WorkflowRef != mapping.TrustedWorkflowRef ||
                !first.Composition.WorkflowTrustDecision.IsTrusted ||
                observer.ObserveCalls != 2 ||
                observer.DownloadCalls != 2 ||
                workflowReader.Calls != 2 ||
                ledger.GetAll().Count != 1)
                throw new InvalidOperationException("Provider evidence staging did not preserve the exact persisted dispatch/run binding or replay-safe packet admission.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public static async Task RejectsHostTrustBaselineMismatchBeforeProviderAccess()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-provider-trust-baseline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, mapping) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var ledger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var policy = new ServerAppCiAiProviderTrustPolicy(
                mapping.Repository, mapping.TrustedWorkflowRef, new string('f', 40));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, ledger, fixture.Profile,
                trustPolicy: policy);

            var rejected = false;
            try
            {
                await staging.StageAsync(mapping.RequestId);
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }

            if (!rejected || observer.ObserveCalls != 0 || observer.DownloadCalls != 0 ||
                workflowReader.Calls != 0 || ledger.GetAll().Count != 0)
                throw new InvalidOperationException(
                    "A dispatch outside the immutable host trust baseline reached provider access or evidence admission.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public static async Task HumanApprovalLedgerBindsExactPacketAndReplays()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-evidence-approval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var admissionLedger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, admissionLedger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));
            var staged = await staging.StageAsync("stage-request");

            var approvalPath = Path.Combine(directory, "approvals.jsonl");
            var approvals = new JsonlServerAppCiAiEvidenceApprovalLedger(approvalPath, fixture.Profile);
            var approver = Guid.NewGuid();
            var first = approvals.RecordDecision(
                staged.Dispatch, staged.Admission.Receipt, staged.Composition.WorkflowTrustDecision,
                approver, ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed the exact packet digest.");
            var retry = approvals.RecordDecision(
                staged.Dispatch, staged.Admission.Receipt, staged.Composition.WorkflowTrustDecision,
                approver, ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed the exact packet digest.");
            var changedDecision = approvals.RecordDecision(
                staged.Dispatch, staged.Admission.Receipt, staged.Composition.WorkflowTrustDecision,
                approver, ServerAppCiAiEvidenceApprovalDecision.Rejected, "Changed decision.");

            var restarted = new JsonlServerAppCiAiEvidenceApprovalLedger(approvalPath, fixture.Profile);
            var replayed = restarted.GetByRequestId("stage-request");
            var changedTask = staged.Dispatch with
            {
                Mapping = staged.Dispatch.Mapping with { TaskId = "different-task" }
            };
            var changedIdentity = restarted.RecordDecision(
                changedTask, staged.Admission.Receipt, staged.Composition.WorkflowTrustDecision,
                approver, ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed the exact packet digest.");

            if (first.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Recorded ||
                retry.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Duplicate ||
                changedDecision.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Conflict ||
                changedIdentity.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Conflict ||
                replayed is null || replayed != first.Receipt ||
                restarted.GetAll().Count != 1 ||
                replayed.PacketSha256 != staged.Admission.Receipt.PacketSha256 ||
                replayed.ApproverProfileId != approver ||
                replayed.Decision != ServerAppCiAiEvidenceApprovalDecision.Approved)
                throw new InvalidOperationException("Human approval was not durably bound to the exact packet, dispatch, task, and approver identity.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public static async Task PreviouslyApprovedEvidenceIsRejectedAfterWorkflowTrustChanges()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-evidence-approval-policy-change-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var admissionLedger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, new FakeProviderObserver(fixture.Observation, fixture.Archives),
                workflowReader, admissionLedger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));
            var staged = await staging.StageAsync("stage-request");
            var approvals = new JsonlServerAppCiAiEvidenceApprovalLedger(
                Path.Combine(directory, "approvals.jsonl"), fixture.Profile);
            var acceptor = new FakeExecutionEvidenceAcceptor();
            var coordinator = new ServerAppCiAiEvidenceApprovalCoordinator(
                mappings, admissionLedger, approvals, workflowReader, acceptor, fixture.Profile);
            var (human, settings) = await CreateHumanIdentityAsync(
                directory, "policy-change-approver", includeDecisionScope: true);

            _ = await coordinator.RecordDecisionAsync(
                "stage-request", staged.Admission.Receipt.PacketSha256, human, settings,
                ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed trusted workflow revision.");

            workflowReader.SetApprovedBytes(Encoding.UTF8.GetBytes("changed approved protected workflow bytes"));
            var rejected = false;
            try
            {
                await coordinator.ApplyApprovedAsync(
                    "stage-request", staged.Admission.Receipt.PacketSha256, human, settings);
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }

            if (!rejected || acceptor.Calls != 0)
                throw new InvalidOperationException("An earlier approval remained actionable after current protected-workflow trust changed.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    public static async Task RejectsHumanApprovalWithoutTrustedWorkflowDecision()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-evidence-untrusted-approval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var admissionLedger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, admissionLedger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));
            var staged = await staging.StageAsync("stage-request");
            var untrusted = ServerAppCiAiProviderEvidencePacketComposer.Compose(
                fixture.Request, fixture.Observation, fixture.Archives, fixture.Profile,
                fixture.EventSha, fixture.CheckoutRef, fixture.CheckoutSha, fixture.WorkflowSha,
                "refs/heads/development", fixture.WorkflowSha, fixture.WorkflowBytes,
                Encoding.UTF8.GetBytes("different protected workflow bytes"));
            var approvals = new JsonlServerAppCiAiEvidenceApprovalLedger(
                Path.Combine(directory, "approvals.jsonl"), fixture.Profile);

            var rejected = false;
            try
            {
                approvals.RecordDecision(
                    staged.Dispatch, staged.Admission.Receipt, untrusted.WorkflowTrustDecision,
                    Guid.NewGuid(), ServerAppCiAiEvidenceApprovalDecision.Approved);
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }

            if (!rejected || approvals.GetAll().Count != 0)
                throw new InvalidOperationException("Untrusted protected-workflow evidence received a durable human approval.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
    public static async Task RejectsWorkflowBytesBoundToWrongRevision()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-provider-workflow-revision-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes, mismatchRunSha: true);
            var ledger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, ledger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));

            var rejected = false;
            try
            {
                await staging.StageAsync("stage-request");
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }

            if (!rejected || workflowReader.Calls != 1 || ledger.GetAll().Count != 0)
                throw new InvalidOperationException("Workflow bytes returned for a different immutable SHA were admitted.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
    public static async Task RejectsUnboundDispatchBeforeProviderAccess()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-provider-unbound-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: false);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var ledger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, ledger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));

            var rejected = false;
            try
            {
                await staging.StageAsync("stage-request");
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }

            if (!rejected || observer.ObserveCalls != 0 || observer.DownloadCalls != 0 ||
                workflowReader.Calls != 0 || ledger.GetAll().Count != 0)
                throw new InvalidOperationException("An unbound dispatch reached provider or artifact processing.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (JsonlCiAiRequestTaskMappingJournal Journal, CiAiRequestTaskMapping Mapping)
        CreateBoundDispatch(TestFixture fixture, string directory, bool bindRun)
    {
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        var mapping = new CiAiRequestTaskMapping(
            CiAiRequestTaskMapping.CurrentSchemaVersion,
            "stage-request",
            "stage-operation",
            "stage-idempotency",
            "stage-task",
            "stage-correlation",
            fixture.Request.Repository,
            "refs/heads/feature/candidate",
            fixture.Request.ProviderHeadSha,
            fixture.Request.WorkflowPath,
            "refs/heads/development",
            fixture.WorkflowSha,
            fixture.Profile.RequiredJobName,
            "Resolve candidate",
            "Verify candidate",
            "github-actions",
            "https://github.com/",
            "https://serverapp.example.test/api/v1/integrations/ciai/artifact-ready",
            "serverapp-receiver",
            createdAt,
            createdAt.AddHours(2)).Validate();
        var journal = new JsonlCiAiRequestTaskMappingJournal(
            Path.Combine(directory, "mappings.jsonl"));
        if (journal.CreateDispatchIntent(mapping) != CiAiRequestMappingAppendOutcome.Appended)
            throw new InvalidOperationException("Test dispatch intent was not persisted.");
        if (bindRun)
        {
            var binding = new CiAiDispatchRunBinding(
                fixture.Request.RunId,
                fixture.Request.RunAttempt,
                fixture.Request.Repository,
                fixture.Request.WorkflowPath,
                mapping.TrustedWorkflowRef,
                mapping.TrustedWorkflowSha,
                mapping.CandidateRef,
                mapping.CandidateSha,
                "workflow_dispatch",
                createdAt.AddSeconds(1));
            if (journal.BindRun(mapping.RequestId, binding, createdAt.AddSeconds(2)) !=
                CiAiRequestMappingAppendOutcome.Appended)
                throw new InvalidOperationException("Test provider run was not bound to the dispatch.");
        }
        return (journal, mapping);
    }

    private sealed class FakeProviderObserver : IServerAppCiAiProviderRunObserver
    {
        private readonly ServerAppCiAiProviderRunObservation _observation;
        private readonly ServerAppCiAiProviderArtifactArchives _archives;

        public FakeProviderObserver(
            ServerAppCiAiProviderRunObservation observation,
            ServerAppCiAiProviderArtifactArchives archives)
        {
            _observation = observation;
            _archives = archives;
        }

        public int ObserveCalls { get; private set; }
        public int DownloadCalls { get; private set; }

        public Task<ServerAppCiAiProviderRunObservation> ObserveAsync(
            ServerAppCiAiProviderRunRequest request,
            CancellationToken cancellationToken = default)
        {
            ObserveCalls++;
            return Task.FromResult(_observation);
        }

        public Task<ServerAppCiAiProviderArtifactArchives> DownloadObservedArtifactsAsync(
            ServerAppCiAiProviderRunRequest request,
            ServerAppCiAiProviderRunObservation observation,
            CancellationToken cancellationToken = default)
        {
            DownloadCalls++;
            return Task.FromResult(_archives);
        }
    }

    private sealed class FakeWorkflowDefinitionReader : IServerAppCiAiWorkflowDefinitionReader
    {
        private readonly byte[] _bytes;
        private byte[] _approvedBytes;
        private readonly bool _mismatchRunSha;
        public FakeWorkflowDefinitionReader(byte[] bytes, bool mismatchRunSha = false)
        {
            _bytes = bytes;
            _approvedBytes = bytes;
            _mismatchRunSha = mismatchRunSha;
        }
        public int Calls { get; private set; }
        public void SetApprovedBytes(byte[] bytes) =>
            _approvedBytes = bytes ?? throw new ArgumentNullException(nameof(bytes));

        public Task<ServerAppCiAiWorkflowDefinitionBytes> ReadAsync(
            string repository,
            string workflowPath,
            string runWorkflowRef,
            string runWorkflowSha,
            string approvedProtectedRef,
            string approvedProtectedRevisionSha,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (string.IsNullOrWhiteSpace(repository) || string.IsNullOrWhiteSpace(workflowPath) ||
                string.IsNullOrWhiteSpace(runWorkflowRef) || string.IsNullOrWhiteSpace(runWorkflowSha) ||
                string.IsNullOrWhiteSpace(approvedProtectedRef) ||
                string.IsNullOrWhiteSpace(approvedProtectedRevisionSha))
                throw new InvalidOperationException("Workflow reader received incomplete immutable identity.");
            return Task.FromResult(new ServerAppCiAiWorkflowDefinitionBytes(
                repository, workflowPath, runWorkflowRef,
                _mismatchRunSha ? new string('f', 40) : runWorkflowSha,
                approvedProtectedRef, approvedProtectedRevisionSha, _bytes, _approvedBytes));
        }
    }

    public static async Task ApprovalCoordinatorRequiresHumanScopesAndAppliesOnlyApprovedDigest()
    {
        using var fixture = await TestFixture.CreateAsync(workflowDispatch: true);
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-evidence-approval-coordinator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var (mappings, _) = CreateBoundDispatch(fixture, directory, bindRun: true);
            var observer = new FakeProviderObserver(fixture.Observation, fixture.Archives);
            var workflowReader = new FakeWorkflowDefinitionReader(fixture.WorkflowBytes);
            var admissionLedger = new JsonlServerAppCiAiEvidenceAdmissionLedger(
                Path.Combine(directory, "admissions.jsonl"));
            var staging = new ServerAppCiAiProviderEvidenceStagingService(
                mappings, observer, workflowReader, admissionLedger, fixture.Profile,
                trustPolicy: CreateTrustPolicy(fixture.Mapping));
            var staged = await staging.StageAsync("stage-request");
            var approvalLedger = new JsonlServerAppCiAiEvidenceApprovalLedger(
                Path.Combine(directory, "approvals.jsonl"), fixture.Profile);
            var acceptor = new FakeExecutionEvidenceAcceptor();
            var coordinator = new ServerAppCiAiEvidenceApprovalCoordinator(
                mappings, admissionLedger, approvalLedger, workflowReader, acceptor, fixture.Profile);

            var (readOnlyHuman, readOnlySettings) = await CreateHumanIdentityAsync(
                directory, "read-only-human", includeDecisionScope: false);
            var readerCallsBeforeUnauthorizedDecision = workflowReader.Calls;
            var unauthorized = false;
            try
            {
                await coordinator.RecordDecisionAsync(
                    "stage-request", staged.Admission.Receipt.PacketSha256, readOnlyHuman, readOnlySettings,
                    ServerAppCiAiEvidenceApprovalDecision.Approved);
            }
            catch (UnauthorizedAccessException)
            {
                unauthorized = true;
            }
            var readerCallsAfterUnauthorizedDecision = workflowReader.Calls;

            var (human, settings) = await CreateHumanIdentityAsync(
                directory, "approved-human", includeDecisionScope: true);
            var review = await coordinator.GetReviewAsync("stage-request", human, settings);
            var noApprovalApply = false;
            try
            {
                await coordinator.ApplyApprovedAsync(
                    "stage-request", staged.Admission.Receipt.PacketSha256, human, settings);
            }
            catch (UnauthorizedAccessException)
            {
                noApprovalApply = true;
            }

            var wrongDigestRejected = false;
            try
            {
                await coordinator.RecordDecisionAsync(
                    "stage-request", new string('f', 64), human, settings,
                    ServerAppCiAiEvidenceApprovalDecision.Approved);
            }
            catch (UnauthorizedAccessException)
            {
                wrongDigestRejected = true;
            }

            var decision = await coordinator.RecordDecisionAsync(
                "stage-request", staged.Admission.Receipt.PacketSha256, human, settings,
                ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed exact provider evidence.");
            var retry = await coordinator.RecordDecisionAsync(
                "stage-request", staged.Admission.Receipt.PacketSha256, human, settings,
                ServerAppCiAiEvidenceApprovalDecision.Approved, "Reviewed exact provider evidence.");
            var callsBeforeApply = acceptor.Calls;
            var applied = await coordinator.ApplyApprovedAsync(
                "stage-request", staged.Admission.Receipt.PacketSha256, human, settings);

            if (!unauthorized || !noApprovalApply || !wrongDigestRejected ||
                workflowReader.Calls == readerCallsBeforeUnauthorizedDecision ||
                !review.WorkflowTrustDecision.IsTrusted ||
                decision.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Recorded ||
                retry.Disposition != ServerAppCiAiEvidenceApprovalDisposition.Duplicate ||
                callsBeforeApply != 0 || acceptor.Calls != 1 ||
                applied != CiAiWorkflowEvidenceAcceptanceOutcome.Accepted ||
                acceptor.PacketSha256 != staged.Admission.Receipt.PacketSha256 ||
                acceptor.Dispatch?.Mapping.TaskId != staged.Dispatch.Mapping.TaskId ||
                !acceptor.TrustDecisionTrusted || acceptor.RequiredCheckCount != 1)
                throw new InvalidOperationException("Human OIDC scopes, exact-digest approval, or the post-approval Execution gate did not behave correctly.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<(ServerAppOidcHumanIdentity Identity, ServerAppOidcSettings Settings)>
        CreateHumanIdentityAsync(string root, string suffix, bool includeDecisionScope)
    {
        var profileDirectory = Path.Combine(root, suffix + "-profiles");
        Directory.CreateDirectory(profileDirectory);
        var profileId = ProfileId.New();
        var store = new FileProfileExternalIdentityBindingStore(profileDirectory);
        await store.TryAddAsync(new ProfileExternalIdentityBinding(
            profileId, new ExternalIdentityReference("https://human.example/", suffix + "-subject")));
        var settings = new ServerAppOidcSettings(
            new ServerAppOidcAuthority("https://human.example/", "serverapp-human"),
            new ServerAppOidcAuthority("https://producer.example/", "serverapp-producer"),
            "serverapp:approvals:read",
            "serverapp:approvals:decide",
            "https://producer.example/",
            "ciai-service-principal",
            "TrentBest/CiAi",
            "repository",
            "ciai:artifact:write",
            "serverapp-ci-ai",
            new HashSet<ProfileId> { profileId },
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TrentBest/ServerApp" },
            profileDirectory);
        var scopes = includeDecisionScope
            ? settings.HumanReadScope + " " + settings.HumanDecideScope
            : settings.HumanReadScope;
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://human.example/"),
            new Claim(ServerAppAuthenticationSchemes.ExternalSubjectClaim, suffix + "-subject"),
            new Claim("scope", scopes)
        ], ServerAppAuthenticationSchemes.Human));
        var services = new ServiceCollection();
        services.AddSingleton<IAuthenticationService>(new ContractAuthenticationService(principal));
        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var identity = await new ServerAppOidcHumanProfileResolver(store, settings).ResolveAsync(context)
            ?? throw new InvalidOperationException("Test human principal did not resolve through the Profiles binding store.");
        return (identity, settings);
    }

    private sealed class ContractAuthenticationService : IAuthenticationService
    {
        private readonly ClaimsPrincipal _principal;
        public ContractAuthenticationService(ClaimsPrincipal principal) => _principal = principal;
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(scheme == ServerAppAuthenticationSchemes.Human
                ? AuthenticateResult.Success(new AuthenticationTicket(_principal, ServerAppAuthenticationSchemes.Human))
                : AuthenticateResult.NoResult());
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private sealed class FakeExecutionEvidenceAcceptor : IServerAppCiAiExecutionEvidenceAcceptor
    {
        public int Calls { get; private set; }
        public string? PacketSha256 { get; private set; }
        public CiAiRequestTaskMappingSnapshot? Dispatch { get; private set; }
        public bool TrustDecisionTrusted { get; private set; }
        public int RequiredCheckCount { get; private set; }

        public CiAiWorkflowEvidenceAcceptanceOutcome Accept(
            CiAiRequestTaskMappingSnapshot dispatch,
            ReadOnlyMemory<byte> packetBytes,
            CiWorkflowDefinitionTrustDecision trustDecision,
            IEnumerable<CiWorkflowRequiredCheckBinding> expectedRequiredChecks,
            DateTimeOffset now)
        {
            Calls++;
            Dispatch = dispatch;
            PacketSha256 = Convert.ToHexString(SHA256.HashData(packetBytes.Span)).ToLowerInvariant();
            TrustDecisionTrusted = trustDecision.IsTrusted;
            RequiredCheckCount = expectedRequiredChecks.Count();
            return CiAiWorkflowEvidenceAcceptanceOutcome.Accepted;
        }
    }
    private sealed class TestFixture : IDisposable
    {
        private TestFixture(
            CiWorkflowObserverProfile profile,
            ServerAppCiAiProviderRunRequest request,
            ServerAppCiAiProviderRunObservation observation,
            ServerAppCiAiProviderArtifactArchives archives,
            string eventSha,
            string checkoutRef,
            string checkoutSha,
            string workflowSha,
            byte[] workflowBytes,
            CiPullRequestProviderIdentity? pullRequestIdentity,
            string pullRequestBaseSha)
        {
            Profile = profile;
            Request = request;
            Observation = observation;
            Archives = archives;
            EventSha = eventSha;
            CheckoutRef = checkoutRef;
            CheckoutSha = checkoutSha;
            WorkflowSha = workflowSha;
            WorkflowBytes = workflowBytes;
            PullRequestIdentity = pullRequestIdentity;
            PullRequestBaseSha = pullRequestBaseSha;
        }

        public CiWorkflowObserverProfile Profile { get; }
        public ServerAppCiAiProviderRunRequest Request { get; }
        public ServerAppCiAiProviderRunObservation Observation { get; }
        public ServerAppCiAiProviderArtifactArchives Archives { get; }
        public string EventSha { get; }
        public string CheckoutRef { get; }
        public string CheckoutSha { get; }
        public string WorkflowSha { get; }
        public byte[] WorkflowBytes { get; }
        public CiPullRequestProviderIdentity? PullRequestIdentity { get; }
        public string PullRequestBaseSha { get; }

        public void Dispose() { }

        public static async Task<TestFixture> CreateAsync(
            bool pullRequest = false,
            bool workflowDispatch = false,
            bool malformedProvenanceArchive = false,
            bool failedTestResults = false)
        {
            const string repository = "TrentBest/ServerApp";
            const string workflowPath = ".github/workflows/ci.yml";
            const long runId = 42;
            const int attempt = 1;
            var profile = new CiWorkflowObserverProfile(
                "serverapp-composition-contract-v1",
                workflowPath,
                "serverapp-provenance-{runId}-{attempt}",
                "serverapp-results-{runId}-{attempt}",
                "workflow-provenance.json",
                "results.trx",
                "GitHub Actions",
                "contract",
                "contract");

            var providerHeadSha = new string('a', 40);
            var workflowSha = new string('b', 40);
            var baseSha = new string('c', 40);
            var mergeSha = new string('d', 40);
            var eventName = pullRequest ? "pull_request" : workflowDispatch ? "workflow_dispatch" : "push";
            var eventRef = pullRequest ? "refs/pull/7/merge" : workflowDispatch ? "refs/heads/feature/candidate" : "refs/heads/development";
            var eventSha = pullRequest ? mergeSha : providerHeadSha;
            var checkoutRef = eventRef;
            var checkoutSha = eventSha;
            var workflowRef = "refs/heads/development";
            var pullRequestObservation = pullRequest
                ? new CiProviderPullRequestObservation(7, "feature/candidate", providerHeadSha, "development", baseSha)
                : null;
            var pullRequestIdentity = pullRequest
                ? new CiPullRequestProviderIdentity(7, "feature/candidate", providerHeadSha, "development",
                    baseSha, mergeSha, new[] { providerHeadSha, baseSha })
                : null;

            var provenanceJson = JsonSerializer.Serialize(new
            {
                schema = CiWorkflowProvenanceRecord.CurrentSchema,
                repository,
                runId,
                runAttempt = attempt,
                workflow = new
                {
                    @ref = $"{repository}/{workflowPath}@{workflowRef}",
                    sha = workflowSha
                },
                @event = new
                {
                    name = eventName,
                    @ref = eventRef,
                    sha = eventSha,
                    pullRequest = pullRequest
                        ? new
                        {
                            number = 7,
                            head = new { @ref = "feature/candidate", sha = providerHeadSha },
                            @base = new { @ref = "development", sha = baseSha }
                        }
                        : null
                },
                checkout = new { @ref = checkoutRef, sha = checkoutSha }
            });

            byte[] provenanceArchive;
            if (malformedProvenanceArchive)
            {
                provenanceArchive = Encoding.UTF8.GetBytes("not a zip archive");
            }
            else
            {
                using var buffer = new MemoryStream();
                using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = zip.CreateEntry(profile.ProvenanceEntryName, CompressionLevel.Optimal);
                    await using var entryStream = entry.Open();
                    await using var writer = new StreamWriter(entryStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    await writer.WriteAsync(provenanceJson);
                }
                provenanceArchive = buffer.ToArray();
            }

            var testArchive = CreateTestResultsArchive(profile.TrxEntryName, failedTestResults);
            const long provenanceArtifactId = 101;
            const long testArtifactId = 102;
            var now = DateTimeOffset.UtcNow;
            var metadata = new Dictionary<long, object>
            {
                [provenanceArtifactId] = ArtifactMetadata(
                    repository, runId, providerHeadSha, provenanceArtifactId,
                    profile.ProvenanceArtifactName(runId, attempt), provenanceArchive, now),
                [testArtifactId] = ArtifactMetadata(
                    repository, runId, providerHeadSha, testArtifactId,
                    profile.TestArtifactName(runId, attempt), testArchive, now)
            };

            using var http = new HttpClient(new ArtifactMetadataHandler(metadata));
            var collector = new GitHubActionsArtifactCollector(http);
            var provenanceArtifact = await collector.GetArtifactAsync(
                repository, provenanceArtifactId, runId, providerHeadSha);
            var testArtifact = await collector.GetArtifactAsync(
                repository, testArtifactId, runId, providerHeadSha);

            var snapshot = new CiRunSnapshot(
                repository,
                runId,
                "ServerApp CI",
                providerHeadSha,
                CiRunStatus.Completed,
                CiRunConclusion.Success,
                new Uri($"https://github.com/{repository}/actions/runs/{runId}"),
                now);
            var runObservation = new CiWorkflowRunObservation(
                snapshot,
                attempt,
                workflowPath,
                eventName,
                pullRequest ? new[] { 7 } : Array.Empty<int>())
            {
                WorkflowRef = workflowRef,
                EventRef = eventRef,
                PullRequestIdentities = pullRequest && pullRequestObservation is not null
                    ? new[] { pullRequestObservation }
                    : Array.Empty<CiProviderPullRequestObservation>()
            };
            var runCollection = new CiWorkflowRunCollection(
                repository, providerHeadSha, new[] { runObservation }, 1, 1, false);

            var jobId = 99L;
            var jobObservation = new CiWorkflowJobObservation(
                jobId,
                runId,
                attempt,
                profile.RequiredJobName,
                "completed",
                "success",
                new Uri($"https://github.com/{repository}/actions/runs/{runId}/job/{jobId}"),
                Array.Empty<CiWorkflowStepObservation>())
            {
                StartedAt = now.AddMinutes(-1),
                CompletedAt = now
            };
            var jobCollection = new CiWorkflowJobCollection(
                repository, runId, attempt, new[] { jobObservation }, 1, 1, false);

            var observation = new ServerAppCiAiProviderRunObservation(
                runCollection,
                runObservation,
                jobCollection,
                provenanceArtifact,
                testArtifact,
                profile.Id,
                now);
            var archives = new ServerAppCiAiProviderArtifactArchives(
                provenanceArchive,
                testArchive,
                provenanceArtifactId,
                testArtifactId,
                Sha256(provenanceArchive),
                Sha256(testArchive));
            var request = new ServerAppCiAiProviderRunRequest(
                repository,
                workflowPath,
                providerHeadSha,
                runId,
                attempt,
                eventName,
                eventRef,
                workflowRef);

            return new TestFixture(
                profile, request, observation, archives, eventSha, checkoutRef,
                checkoutSha, workflowSha, Encoding.UTF8.GetBytes("protected workflow definition"),
                pullRequestIdentity, baseSha);
        }

        private static object ArtifactMetadata(
            string repository,
            long runId,
            string headSha,
            long artifactId,
            string name,
            byte[] archive,
            DateTimeOffset now) => new
        {
            id = artifactId,
            name,
            size_in_bytes = archive.Length,
            digest = "sha256:" + Sha256(archive),
            expired = false,
            created_at = now.AddMinutes(-1),
            expires_at = now.AddDays(1),
            workflow_run = new { id = runId, head_sha = headSha },
            archive_download_url = $"https://api.github.com/repos/{repository}/actions/artifacts/{artifactId}/zip"
        };

        private static byte[] CreateTestResultsArchive(string entryName, bool failed)
        {
            var passed = failed ? 1 : 2;
            var failedCount = failed ? 1 : 0;
            var trx = $"""
                <?xml version="1.0" encoding="utf-8"?>
                <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
                  <ResultSummary outcome="Completed">
                    <Counters total="2" executed="2" passed="{passed}" failed="{failedCount}" error="0" timeout="0" aborted="0" inconclusive="0" notExecuted="0" />
                  </ResultSummary>
                </TestRun>
                """;
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(trx);
            }
            return buffer.ToArray();
        }

        private static string Sha256(byte[] bytes) =>
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private sealed class ArtifactMetadataHandler(
            IReadOnlyDictionary<long, object> metadata) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var idText = request.RequestUri?.Segments.LastOrDefault()?.TrimEnd('/');
                if (!long.TryParse(idText, out var id) || !metadata.TryGetValue(id, out var value))
                    throw new InvalidOperationException("Unexpected provider artifact metadata request.");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(value)
                });
            }
        }
    }
    private static ServerAppCiAiProviderTrustPolicy CreateTrustPolicy(CiAiRequestTaskMapping mapping) =>
        new(mapping.Repository, mapping.TrustedWorkflowRef, mapping.TrustedWorkflowSha);

}
