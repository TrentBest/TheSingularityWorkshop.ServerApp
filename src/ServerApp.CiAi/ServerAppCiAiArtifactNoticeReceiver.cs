using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ServerApp.Authentication;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

/// <summary>
/// Bounded host policy for the first CiAi notice-receipt stage. Retrieval URLs must be
/// credential-free and hosted at the pre-registered artifact origin because the exact
/// notice body is retained by the Execution receipt ledger.
/// </summary>
public sealed record ServerAppCiAiNoticeReceiverOptions
{
    public ServerAppCiAiNoticeReceiverOptions(
        string receiverIdentity,
        long maximumArtifactBytes,
        TimeSpan clockSkew)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverIdentity);
        if (receiverIdentity.Length > 200 || receiverIdentity.Any(character =>
            char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("Receiver identity must be bounded and contain no whitespace or control characters.", nameof(receiverIdentity));
        if (maximumArtifactBytes is <= 0 or > 64 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maximumArtifactBytes));
        if (clockSkew < TimeSpan.Zero || clockSkew > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(clockSkew));

        ReceiverIdentity = receiverIdentity;
        MaximumArtifactBytes = maximumArtifactBytes;
        ClockSkew = clockSkew;
    }

    public string ReceiverIdentity { get; }
    public long MaximumArtifactBytes { get; }
    public TimeSpan ClockSkew { get; }
}

/// <summary>
/// A durable notice receipt that is explicitly pending independent provider/artifact
/// verification. Receipt persistence is not evidence acceptance or a task transition.
/// </summary>
public sealed record ServerAppCiAiNoticeReceiptResult(
    CiAiArtifactNoticeReceiptOutcome Outcome,
    string RequestId,
    string TaskId,
    long RunId,
    int RunAttempt,
    string ReceiptId,
    string PayloadSha256,
    DateTimeOffset AcceptedAt)
{
    public string Disposition => "pending-independent-verification";
    public string NoticeId { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
}

/// <summary>
/// Authenticates a CiAi producer notice, binds it to one pre-dispatch mapping and one
/// independently bound provider run, then durably records the exact notice bytes.
/// It does not download artifacts, observe provider jobs, accept evidence, or transition tasks.
/// </summary>
public sealed class ServerAppCiAiArtifactNoticeReceiver
{
    private static readonly JsonSerializerOptions NoticeJsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly ICiAiArtifactNoticeAuthenticator _authenticator;
    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly JsonlCiAiArtifactNoticeReceiptLedger _receipts;
    private readonly ServerAppCiAiNoticeReceiverOptions _options;
    private readonly TimeProvider _timeProvider;

    public ServerAppCiAiArtifactNoticeReceiver(
        ICiAiArtifactNoticeAuthenticator authenticator,
        JsonlCiAiRequestTaskMappingJournal mappings,
        JsonlCiAiArtifactNoticeReceiptLedger receipts,
        ServerAppCiAiNoticeReceiverOptions options,
        TimeProvider? timeProvider = null)
    {
        _authenticator = authenticator ?? throw new ArgumentNullException(nameof(authenticator));
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _receipts = receipts ?? throw new ArgumentNullException(nameof(receipts));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Receives the exact UTF-8 JSON body after the caller has applied its HTTP request-size
    /// limit. The method applies an additional 64 KiB bound and never trusts body-supplied sender identity.
    /// </summary>
    public async ValueTask<ServerAppCiAiNoticeReceiptResult> ReceiveAsync(
        ReadOnlyMemory<byte> exactBody,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (exactBody.IsEmpty || exactBody.Length > 64 * 1024)
            throw new InvalidDataException("CiAi artifact notice body must be non-empty and no larger than 64 KiB.");

        ArtifactReadyNotice notice;
        try
        {
            notice = JsonSerializer.Deserialize<ArtifactReadyNotice>(exactBody.Span, NoticeJsonOptions)
                ?? throw new InvalidDataException("CiAi artifact notice body is null.");
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException("CiAi artifact notice body does not match the current strict contract.", exception);
        }

        var senderIdentity = await _authenticator.AuthenticateSenderAsync(cancellationToken).ConfigureAwait(false);
        CiAiArtifactReadyNotice normalizedNotice;
        try
        {
            normalizedNotice = CiAiArtifactReadyNotice.FromUtf8Bytes(
                senderIdentity, notice.NoticeId, notice.Manifest.IdempotencyKey, exactBody.Span).Validate();
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("CiAi notice body failed exact UTF-8 and duplicate-property validation.", exception);
        }
        var acceptedAt = _timeProvider.GetUtcNow();
        var snapshot = _mappings.GetActionable(notice.Manifest.RequestId, acceptedAt);
        var mapping = snapshot.Mapping;
        var runBinding = snapshot.RunBinding
            ?? throw new InvalidOperationException("CiAi notice cannot be accepted before an exact provider run is bound.");

        ValidateNotice(notice, normalizedNotice, senderIdentity, mapping, runBinding, acceptedAt);
        var (outcome, receipt) = _receipts.Accept(normalizedNotice, acceptedAt);
        return new ServerAppCiAiNoticeReceiptResult(
            outcome,
            mapping.RequestId,
            mapping.TaskId,
            runBinding.RunId,
            runBinding.RunAttempt,
            receipt.ReceiptId,
            receipt.PayloadSha256,
            receipt.AcceptedAt)
        {
            NoticeId = notice.NoticeId,
            IdempotencyKey = notice.Manifest.IdempotencyKey
        };
    }

    private void ValidateNotice(
        ArtifactReadyNotice notice,
        CiAiArtifactReadyNotice normalizedNotice,
        string senderIdentity,
        CiAiRequestTaskMapping mapping,
        CiAiDispatchRunBinding runBinding,
        DateTimeOffset now)
    {
        var manifest = notice.Manifest;
        if (!string.Equals(senderIdentity, mapping.ProviderIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Authenticated CiAi sender is not the provider registered for this dispatch.");
        if (!string.Equals(manifest.RequestId, mapping.RequestId, StringComparison.Ordinal) ||
            !string.Equals(manifest.OperationId, mapping.OperationId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi artifact manifest does not match the persisted request and operation identity.");
        if (!string.Equals(manifest.ProviderRepository, mapping.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.SourceSha, mapping.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.ImplementationRevision, mapping.TrustedWorkflowSha, StringComparison.OrdinalIgnoreCase) ||
            manifest.ProviderRunId != runBinding.RunId)
            throw new UnauthorizedAccessException("CiAi artifact manifest is not bound to the persisted repository, candidate, trusted workflow, and exact provider run.");
        if (!string.Equals(manifest.CapabilityId, CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId, StringComparison.Ordinal) ||
            !string.Equals(manifest.CapabilityVersion, CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityVersion, StringComparison.Ordinal) ||
            !string.Equals(manifest.MediaType, CiWorkflowEvidenceExecutionNoticeEnqueuer.MediaType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("CiAi artifact notice does not identify the registered workflow-evidence v1 capability.");
        if (!string.Equals(manifest.ClientIdentity, _options.ReceiverIdentity, StringComparison.Ordinal) ||
            !string.Equals(notice.RecipientIdentity, _options.ReceiverIdentity, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi artifact is not addressed to this registered ServerApp receiver.");

        var identity = new CiAiArtifactDeliveryIdentity(mapping.RequestId, mapping.OperationId, mapping.IdempotencyKey);
        var capabilityScope = $"{CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId}:run-{runBinding.RunId}:attempt-{runBinding.RunAttempt}";
        var expectedIdempotencyKey = identity.DeriveIdempotencyKey(capabilityScope);
        if (!string.Equals(manifest.IdempotencyKey, expectedIdempotencyKey, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi artifact idempotency key does not match the persisted dispatch and exact run attempt.");

        var expectedNoticeId = CreateStableNoticeId(expectedIdempotencyKey);
        if (!string.Equals(notice.NoticeId, expectedNoticeId, StringComparison.Ordinal) ||
            !string.Equals(normalizedNotice.NoticeId, expectedNoticeId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi notice ID does not match the stable dispatch/run-attempt identity.");

        var expectedOrigin = new Uri(mapping.ArtifactOrigin, UriKind.Absolute);
        var retrievalUri = manifest.RetrievalUri;
        if (!string.Equals(expectedOrigin.GetLeftPart(UriPartial.Authority),
                retrievalUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("CiAi artifact retrieval destination is outside the pre-registered artifact origin.");
        if (!string.IsNullOrEmpty(retrievalUri.Query))
            throw new InvalidDataException("CiAi artifact retrieval URI must not contain query credentials because the exact notice body is durably retained.");
        if (manifest.SizeBytes is <= 0 || manifest.SizeBytes > _options.MaximumArtifactBytes)
            throw new InvalidDataException("CiAi artifact size is outside the configured host bound.");
        if (!string.Equals(manifest.DigestAlgorithm, "SHA-256", StringComparison.Ordinal) ||
            manifest.Digest.Length != 64 || !manifest.Digest.All(Uri.IsHexDigit))
            throw new InvalidDataException("CiAi artifact manifest must carry a full SHA-256 digest.");

        if (manifest.CreatedAt < runBinding.BoundAt ||
            manifest.CreatedAt > now + _options.ClockSkew ||
            notice.NotifiedAt > now + _options.ClockSkew ||
            manifest.ExpiresAt <= now ||
            manifest.ExpiresAt > mapping.ExpiresAt)
            throw new InvalidDataException("CiAi artifact creation, notification, or expiry is outside the bound dispatch validity window.");
    }

    private static string CreateStableNoticeId(string idempotencyKey)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey));
        return "ciai-workflow-evidence-" + Convert.ToHexString(digest).ToLowerInvariant();
    }
}
