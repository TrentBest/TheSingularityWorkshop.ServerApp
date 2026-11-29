using System.Text.Json;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// One authenticated producer notice and independently accepted workflow packet, paired
/// with the separately verified test-results archive used only for diagnostics.
/// </summary>
public sealed class ServerAppAcceptedCiAiEvidence
{
    internal ServerAppAcceptedCiAiEvidence(
        CiAiRequestTaskMappingSnapshot request,
        ExecutionAcceptedCiAiWorkflowEvidence workflowEvidence,
        CiTestResultArtifactArchive testResultsArchive,
        CiTestResultProviderArtifactBinding testResultsSourceBinding,
        CiAiHostObservedSourceArtifactBinding sourceArtifactBinding,
        CiTestResultReport testResultReport,
        DateTimeOffset observedAt)
    {
        Request = request;
        WorkflowEvidence = workflowEvidence;
        TestResultsArchive = testResultsArchive;
        TestResultsSourceBinding = testResultsSourceBinding;
        SourceArtifactBinding = sourceArtifactBinding;
        TestResultReport = testResultReport;
        ObservedAt = observedAt;
    }

    public CiAiRequestTaskMappingSnapshot Request { get; }
    public ExecutionAcceptedCiAiWorkflowEvidence WorkflowEvidence { get; }
    public CiTestResultArtifactArchive TestResultsArchive { get; }
    public CiTestResultProviderArtifactBinding TestResultsSourceBinding { get; }
    public CiAiHostObservedSourceArtifactBinding SourceArtifactBinding { get; }
    public CiTestResultReport TestResultReport { get; }
    public DateTimeOffset ObservedAt { get; }
}

/// <summary>
/// ServerApp composition root for the authenticated CiAi producer → Execution consumer path.
/// Notice authentication, mapping lookup, exact artifact retrieval, independent provider
/// observation, protected workflow trust, and durable V1 packet acceptance are separate gates.
/// All network clients, authenticators, and credential providers are host supplied.
/// </summary>
public sealed class ServerAppCiAiEvidenceHost
{
    private readonly JsonlCiAiRequestTaskMappingJournal _mappingJournal;
    private readonly JsonlCiAiArtifactNoticeReceiptLedger _noticeReceipts;
    private readonly ICiAiArtifactTransport _artifactTransport;
    private readonly string _receiverIdentity;
    private readonly string _providerRepository;
    private readonly IExecutionCiAiProviderRunObserver _providerObserver;
    private readonly IGitHubActionsArtifactArchiveDownloader _artifactDownloader;
    private readonly IGitHubActionsWorkflowDefinitionReader _workflowReader;
    private readonly JsonlCiAiWorkflowEvidencePacketStore _packetStore;
    private readonly CiWorkflowObserverProfile _observerProfile;

    public ServerAppCiAiEvidenceHost(
        JsonlCiAiRequestTaskMappingJournal mappingJournal,
        JsonlCiAiArtifactNoticeReceiptLedger noticeReceipts,
        ICiAiArtifactTransport artifactTransport,
        string receiverIdentity,
        string providerRepository,
        IExecutionCiAiProviderRunObserver providerObserver,
        IGitHubActionsArtifactArchiveDownloader artifactDownloader,
        IGitHubActionsWorkflowDefinitionReader workflowReader,
        JsonlCiAiWorkflowEvidencePacketStore packetStore,
        CiWorkflowObserverProfile observerProfile)
    {
        _mappingJournal = mappingJournal ?? throw new ArgumentNullException(nameof(mappingJournal));
        _noticeReceipts = noticeReceipts ?? throw new ArgumentNullException(nameof(noticeReceipts));
        _artifactTransport = artifactTransport ?? throw new ArgumentNullException(nameof(artifactTransport));
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverIdentity);
        _receiverIdentity = receiverIdentity;
        var canonicalProviderRepository = providerRepository
            ?? throw new ArgumentNullException(nameof(providerRepository));
        var providerRepositoryParts = canonicalProviderRepository.Split('/');
        if (providerRepositoryParts.Length != 2 || providerRepositoryParts.Any(part =>
            string.IsNullOrWhiteSpace(part) || part.Length > 100 ||
            part.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))))
            throw new ArgumentException("Registered CiAi producer repository must use canonical owner/name identity.", nameof(providerRepository));
        _providerRepository = canonicalProviderRepository;
        _providerObserver = providerObserver ?? throw new ArgumentNullException(nameof(providerObserver));
        _artifactDownloader = artifactDownloader ?? throw new ArgumentNullException(nameof(artifactDownloader));
        _workflowReader = workflowReader ?? throw new ArgumentNullException(nameof(workflowReader));
        _packetStore = packetStore ?? throw new ArgumentNullException(nameof(packetStore));
        _observerProfile = observerProfile ?? throw new ArgumentNullException(nameof(observerProfile));
    }

    /// <summary>
    /// Authenticates and durably receipts a notice without asserting that its packet or nested
    /// provider artifact has been accepted. The request ID is used only to select a persisted
    /// mapping; the ingress coordinator re-parses and validates the complete exact body.
    /// </summary>
    public async Task<CiAiArtifactNoticeIngressResult> AcceptNoticeAsync(
        ReadOnlyMemory<byte> exactNoticeBody,
        ICiAiArtifactNoticeAuthenticator requestAuthenticator,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken = default)
    {
        var requestId = ReadRequestId(exactNoticeBody);
        var expectedRequest = _mappingJournal.GetActionable(requestId, receivedAt);
        return await AcceptNoticeAsync(
            expectedRequest, exactNoticeBody, requestAuthenticator, receivedAt, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<CiAiArtifactNoticeIngressResult> AcceptNoticeAsync(
        CiAiRequestTaskMappingSnapshot expectedRequest,
        ReadOnlyMemory<byte> exactNoticeBody,
        ICiAiArtifactNoticeAuthenticator requestAuthenticator,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRequest);
        ArgumentNullException.ThrowIfNull(requestAuthenticator);
        if (receivedAt == default)
            throw new ArgumentException("Notice receipt time is required.", nameof(receivedAt));
        if (expectedRequest.Cancelled)
            throw new InvalidOperationException("Cancelled dispatch intent cannot accept workflow evidence.");

        var expectedMapping = expectedRequest.Mapping.Validate();
        var expectedRunBinding = expectedRequest.RunBinding
            ?? throw new InvalidOperationException("Published workflow evidence requires a persisted exact-run binding.");
        expectedRunBinding.ValidateAgainst(expectedMapping);
        var noticePolicy = new CiAiArtifactNoticeValidationPolicy(
            _receiverIdentity,
            _providerRepository,
            CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId,
            CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityVersion,
            expectedMapping.TrustedWorkflowSha);
        var ingress = new CiAiArtifactNoticeIngress(
            requestAuthenticator, _mappingJournal, noticePolicy, _noticeReceipts);
        return await ingress.AcceptAsync(exactNoticeBody, receivedAt, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the persisted request mapping from the notice's routing identifier, then performs
    /// the full evidence acceptance. The untrusted request ID selects a record only; all authority
    /// and candidate fields are reloaded from the durable host mapping.
    /// </summary>
    public async Task<ServerAppAcceptedCiAiEvidence> AcceptPublishedEvidenceAsync(
        ReadOnlyMemory<byte> exactNoticeBody,
        ICiAiArtifactNoticeAuthenticator requestAuthenticator,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken = default)
    {
        var requestId = ReadRequestId(exactNoticeBody);
        var expectedRequest = _mappingJournal.GetActionable(requestId, receivedAt);
        return await AcceptPublishedEvidenceAsync(
            expectedRequest, exactNoticeBody, requestAuthenticator, receivedAt, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Accepts the exact producer notice body through request-scoped authentication, validates
    /// it against the persisted dispatch mapping, retrieves and hashes the immutable packet,
    /// then independently verifies the provider run and protected workflow before accepting V1.
    /// </summary>
    public async Task<ServerAppAcceptedCiAiEvidence> AcceptPublishedEvidenceAsync(
        CiAiRequestTaskMappingSnapshot expectedRequest,
        ReadOnlyMemory<byte> exactNoticeBody,
        ICiAiArtifactNoticeAuthenticator requestAuthenticator,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedRequest);
        ArgumentNullException.ThrowIfNull(requestAuthenticator);
        if (receivedAt == default)
            throw new ArgumentException("Notice receipt time is required.", nameof(receivedAt));
        if (expectedRequest.Cancelled)
            throw new InvalidOperationException("Cancelled dispatch intent cannot accept workflow evidence.");

        var expectedMapping = expectedRequest.Mapping.Validate();
        var expectedRunBinding = expectedRequest.RunBinding
            ?? throw new InvalidOperationException("Published workflow evidence requires a persisted exact-run binding.");
        expectedRunBinding.ValidateAgainst(expectedMapping);

        // Receipt is durable before artifact retrieval; duplicate retries preserve the same receipt.
        var ingressResult = await AcceptNoticeAsync(
            expectedRequest, exactNoticeBody, requestAuthenticator, receivedAt, cancellationToken)
            .ConfigureAwait(false);

        var validatedRequest = ingressResult.ValidatedNotice.Request;
        EnsureSameDispatch(expectedRequest, validatedRequest);
        var mapping = validatedRequest.Mapping.Validate();
        var runBinding = validatedRequest.RunBinding
            ?? throw new InvalidOperationException("Authenticated artifact notice has no exact-run binding.");

        var retrieval = new CiAiArtifactRetrievalCoordinator(_artifactTransport);
        var retrievedArtifact = await retrieval.RetrieveAndVerifyAsync(
            ingressResult.ValidatedNotice, receivedAt, cancellationToken).ConfigureAwait(false);

        // Re-observe GitHub independently. The notice is metadata, not evidence that the
        // provider run, candidate checkout, or protected workflow actually produced the packet.
        var providerRun = await _providerObserver.ObserveAsync(
            validatedRequest, _observerProfile, receivedAt, cancellationToken).ConfigureAwait(false);
        var expectedProviderEventSha = ServerAppCiAiEvidenceIdentity.ResolveProviderEventSha(mapping, runBinding);

        var provenanceArchive = await _artifactDownloader.DownloadAsync(
            providerRun.ProvenanceArtifact,
            mapping.Repository,
            runBinding.RunId,
            expectedProviderEventSha,
            receivedAt,
            cancellationToken).ConfigureAwait(false);
        var testResultsArchive = await _artifactDownloader.DownloadAsync(
            providerRun.TestResultsArtifact,
            mapping.Repository,
            runBinding.RunId,
            expectedProviderEventSha,
            receivedAt,
            cancellationToken).ConfigureAwait(false);

        // The provider's workflow SHA and the protected workflow-definition SHA are
        // distinct identities. Read both immutable revisions independently; passing the
        // approved bytes twice would silently skip the run-vs-approved content comparison.
        var workflowBytesAtRunRevision = await _workflowReader.ReadAsync(
            mapping.Repository,
            mapping.WorkflowPath,
            providerRun.Run.WorkflowSha,
            cancellationToken).ConfigureAwait(false);
        var workflowBytesAtApprovedRevision = await _workflowReader.ReadAsync(
            mapping.Repository,
            mapping.WorkflowPath,
            mapping.TrustedWorkflowSha,
            cancellationToken).ConfigureAwait(false);

        var accepted = ExecutionCiAiWorkflowEvidenceAcceptanceService.Accept(
            ingressResult,
            retrievedArtifact,
            providerRun,
            provenanceArchive,
            _observerProfile,
            CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId,
            CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityVersion,
            mapping.TrustedWorkflowSha,
            workflowBytesAtRunRevision,
            workflowBytesAtApprovedRevision,
            _packetStore,
            receivedAt);

        var expectedTestArtifactName = _observerProfile.TestArtifactName(runBinding.RunId, runBinding.RunAttempt);
        if (!string.Equals(mapping.SourceArtifactName, expectedTestArtifactName, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Persisted request mapping does not authorize the exact profile-bound test-results artifact name.");

        var requiredJobPolicy = _observerProfile.CreateRequiredJobPolicy(runBinding.RunId, runBinding.RunAttempt);
        var requiredJobs = accepted.Packet.ObservedRun.Jobs.Where(job =>
            job.RunId == runBinding.RunId &&
            job.RunAttempt == runBinding.RunAttempt &&
            string.Equals(job.Name, mapping.JobName, StringComparison.Ordinal)).ToArray();
        if (requiredJobs.Length != 1)
            throw new InvalidDataException("The trusted run does not contain exactly one registered required job for test-result binding.");

        var testResultsBinding = CiTestResultProviderArtifactBinding.FromObservedArtifact(
            providerRun.TestResultsArtifact,
            accepted.Packet,
            requiredJobPolicy,
            requiredJobs[0].JobId,
            mapping.JobKey!);
        var verifiedTestResultsArchive = CiTestResultArtifactArchive.Read(
            testResultsArchive,
            testResultsBinding,
            _observerProfile.TrxEntryName,
            _observerProfile.ProvenanceEntryName);
        var testResultSource = CiTestResultArtifactSource.FromVerifiedProviderObservation(
            accepted.Packet,
            requiredJobPolicy,
            testResultsBinding,
            verifiedTestResultsArchive,
            _observerProfile.TestProviderLabel);
        var testResultReport = CiTestResultReport.ParseAndValidate(
            verifiedTestResultsArchive.TrxBytes,
            accepted.Packet,
            testResultSource,
            requiredJobPolicy,
            receivedAt);

        var sourceArtifactBinding = CiAiHostObservedSourceArtifactBinding.FromVerifiedProviderArtifact(
            mapping,
            runBinding,
            testResultsBinding,
            accepted.Packet,
            requiredJobs[0],
            verifiedTestResultsArchive.TrxBytes,
            receivedAt);

        return new ServerAppAcceptedCiAiEvidence(
            validatedRequest,
            accepted,
            verifiedTestResultsArchive,
            testResultsBinding,
            sourceArtifactBinding,
            testResultReport,
            receivedAt);
    }

    /// <summary>
    /// Accepts the separate ciai.test-results.v1 notice only after the workflow-evidence
    /// packet and provider TRX have already been independently accepted. The report bytes
    /// must exactly match the host's own CiAi parser output from that verified TRX archive.
    /// </summary>
    public async Task<ExecutionVerifiedCiAiReportArtifact> AcceptPublishedDiagnosticReportAsync(
        ServerAppAcceptedCiAiEvidence acceptedEvidence,
        ReadOnlyMemory<byte> exactNoticeBody,
        ICiAiArtifactNoticeAuthenticator requestAuthenticator,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(acceptedEvidence);
        ArgumentNullException.ThrowIfNull(requestAuthenticator);
        var expectedRequest = acceptedEvidence.Request;
        var mapping = expectedRequest.Mapping.Validate();
        var policy = new CiAiArtifactNoticeValidationPolicy(
            _receiverIdentity,
            _providerRepository,
            CiTestResultExecutionNoticeEnqueuer.CapabilityId,
            CiTestResultExecutionNoticeEnqueuer.CapabilityVersion,
            mapping.TrustedWorkflowSha);
        var ingress = new CiAiArtifactNoticeIngress(
            requestAuthenticator, _mappingJournal, policy, _noticeReceipts);
        var ingressResult = await ingress.AcceptAsync(
            exactNoticeBody, receivedAt, cancellationToken).ConfigureAwait(false);
        EnsureSameDispatch(expectedRequest, ingressResult.ValidatedNotice.Request);

        var retrieval = new CiAiArtifactRetrievalCoordinator(_artifactTransport);
        var retrieved = await retrieval.RetrieveAndVerifyAsync(
            ingressResult.ValidatedNotice, receivedAt, cancellationToken).ConfigureAwait(false);
        var verified = ExecutionVerifiedCiAiReportArtifact.Verify(
            retrieved, ingressResult.Receipt, receivedAt);
        var independentlyParsedReport = acceptedEvidence.TestResultReport.ToCanonicalUtf8Bytes();
        if (!verified.Bytes.Span.SequenceEqual(independentlyParsedReport))
            throw new InvalidDataException("Published ciai.test-results.v1 bytes do not match the host's independently parsed exact TRX artifact.");
        return verified;
    }

    private static string ReadRequestId(ReadOnlyMemory<byte> exactNoticeBody)
    {
        const int maximumPayloadBytes = 64 * 1024;
        if (exactNoticeBody.IsEmpty || exactNoticeBody.Length > maximumPayloadBytes)
            throw new ArgumentException("The exact notice body must be non-empty and no larger than 64 KiB.", nameof(exactNoticeBody));
        using var document = JsonDocument.Parse(exactNoticeBody, new JsonDocumentOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = 8
        });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("manifest", out var manifest) ||
            manifest.ValueKind != JsonValueKind.Object ||
            !manifest.TryGetProperty("requestId", out var requestIdElement) ||
            requestIdElement.ValueKind != JsonValueKind.String)
            throw new FormatException("CiAi artifact-ready notice must contain manifest.requestId.");
        var requestId = requestIdElement.GetString();
        if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 128 || requestId.Any(char.IsControl))
            throw new FormatException("CiAi artifact-ready requestId is invalid.");
        return requestId;
    }

    private static void EnsureSameDispatch(
        CiAiRequestTaskMappingSnapshot expected,
        CiAiRequestTaskMappingSnapshot actual)
    {
        var left = expected.Mapping.Validate();
        var right = actual.Mapping.Validate();
        var leftRun = expected.RunBinding
            ?? throw new InvalidOperationException("Expected dispatch has no exact run binding.");
        var rightRun = actual.RunBinding
            ?? throw new InvalidOperationException("Authenticated dispatch has no exact run binding.");
        if (expected.Cancelled || actual.Cancelled ||
            !string.Equals(left.RequestId, right.RequestId, StringComparison.Ordinal) ||
            !string.Equals(left.OperationId, right.OperationId, StringComparison.Ordinal) ||
            !string.Equals(left.IdempotencyKey, right.IdempotencyKey, StringComparison.Ordinal) ||
            !string.Equals(left.TaskId, right.TaskId, StringComparison.Ordinal) ||
            !string.Equals(left.CorrelationId, right.CorrelationId, StringComparison.Ordinal) ||
            !string.Equals(left.Repository, right.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(left.CandidateRef, right.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(left.CandidateSha, right.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(left.WorkflowPath, right.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(left.TrustedWorkflowRef, right.TrustedWorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(left.TrustedWorkflowSha, right.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(left.TrustedEventSha, right.TrustedEventSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(left.ProviderIdentity, right.ProviderIdentity, StringComparison.Ordinal) ||
            !string.Equals(left.JobKey, right.JobKey, StringComparison.Ordinal) ||
            !string.Equals(left.JobName, right.JobName, StringComparison.Ordinal) ||
            !string.Equals(left.SourceArtifactName, right.SourceArtifactName, StringComparison.Ordinal) ||
            !string.Equals(left.ArtifactOrigin, right.ArtifactOrigin, StringComparison.Ordinal) ||
            !string.Equals(left.AcknowledgementDestination, right.AcknowledgementDestination, StringComparison.Ordinal) ||
            !string.Equals(left.AcknowledgementAuthProfileId, right.AcknowledgementAuthProfileId, StringComparison.Ordinal) ||
            left.CreatedAt != right.CreatedAt || left.ExpiresAt != right.ExpiresAt ||
            leftRun.RunId != rightRun.RunId || leftRun.RunAttempt != rightRun.RunAttempt ||
            !string.Equals(leftRun.Event, rightRun.Event, StringComparison.Ordinal) ||
            !string.Equals(leftRun.EventSha, rightRun.EventSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(leftRun.WorkflowRef, rightRun.WorkflowRef, StringComparison.Ordinal) ||
            !string.Equals(leftRun.WorkflowSha, rightRun.WorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(leftRun.CandidateRef, rightRun.CandidateRef, StringComparison.Ordinal) ||
            !string.Equals(leftRun.CandidateSha, rightRun.CandidateSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Authenticated artifact notice resolved a different persisted dispatch identity.");
    }
}
