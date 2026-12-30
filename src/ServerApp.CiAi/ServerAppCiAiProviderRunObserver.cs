using TheSingularityWorkshop.CiAi;



namespace ServerApp.CiAi;

/// <summary>
/// Host-resolved identity for one provider run. Every field must come from the durable
/// dispatch/run binding; none is accepted from the producer notice or downloaded packet.
/// </summary>
public sealed record ServerAppCiAiProviderRunRequest(
    string Repository,
    string WorkflowPath,
    string ProviderHeadSha,
    long RunId,
    int RunAttempt,
    string EventName,
    string EventRef,
    string WorkflowRef)
{
    public ServerAppCiAiProviderRunRequest Validate()
    {
        var parts = Repository?.Split('/') ?? Array.Empty<string>();
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_')))
            throw new ArgumentException("Provider repository must use canonical owner/name identity.", nameof(Repository));
        ValidateWorkflowPath(WorkflowPath);
        ValidateSha(ProviderHeadSha, nameof(ProviderHeadSha));
        if (RunId <= 0 || RunAttempt <= 0)
            throw new ArgumentOutOfRangeException(nameof(RunId), "Exact provider run and attempt identities must be positive.");
        ValidateIdentity(EventName, nameof(EventName), 100);
        ValidateRef(EventRef, nameof(EventRef));
        ValidateRef(WorkflowRef, nameof(WorkflowRef));
        return this;
    }

    private static void ValidateWorkflowPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            !(value.EndsWith(".yml", StringComparison.Ordinal) || value.EndsWith(".yaml", StringComparison.Ordinal)) ||
            value.Contains('\\') || value.Contains(':') || value.Contains('?') || value.Contains('#') ||
            value.Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            throw new ArgumentException("Workflow path must be a safe path under .github/workflows.", nameof(value));
    }

    private static void ValidateSha(string value, string name)
    {
        if (value is not { Length: 40 } || !value.All(Uri.IsHexDigit))
            throw new ArgumentException("Provider head must be a full 40-character hexadecimal SHA.", name);
    }

    private static void ValidateIdentity(string value, string name, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength ||
            value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("Provider identity is invalid.", name);
    }

    private static void ValidateRef(string value, string name)
    {
        ValidateIdentity(value, name, 512);
        if (!value.StartsWith("refs/", StringComparison.Ordinal) || value.Contains('\\') ||
            value.Contains("..", StringComparison.Ordinal) || value.Contains("//", StringComparison.Ordinal))
            throw new ArgumentException("Provider ref must be a safe fully qualified Git ref.", name);
    }
}

/// <summary>
/// Supplies a short-lived, read-only GitHub token. Returning null is permitted for public
/// repositories; the provider collectors still validate all returned identities.
/// </summary>
public interface IServerAppCiAiGitHubCredentialProvider
{
    ValueTask<string?> GetReadTokenAsync(string repository, CancellationToken cancellationToken);
}

/// <summary>
/// Independent provider metadata collected for one exact run attempt. This is observation
/// only: no packet is accepted, no task is transitioned, and no human approval is implied.
/// </summary>
public sealed record ServerAppCiAiProviderRunObservation(
    CiWorkflowRunCollection RunCollection,
    CiWorkflowRunObservation Run,
    CiWorkflowJobCollection JobCollection,
    CiProviderArtifactObservation ProvenanceArtifact,
    CiProviderArtifactObservation TestResultsArtifact,
    string ObserverProfileId,
    DateTimeOffset ObservedAt);

/// <summary>
/// ServerApp-owned composition around the pinned CiAi read-only GitHub collectors.
/// The profile is supplied by host policy, while run identity is resolved from durable
/// dispatch state. Truncated discovery and ambiguous run attempts fail closed.
/// </summary>
public interface IServerAppCiAiProviderRunObserver
{
    Task<ServerAppCiAiProviderRunObservation> ObserveAsync(
        ServerAppCiAiProviderRunRequest request,
        CancellationToken cancellationToken = default);

    Task<ServerAppCiAiProviderArtifactArchives> DownloadObservedArtifactsAsync(
        ServerAppCiAiProviderRunRequest request,
        ServerAppCiAiProviderRunObservation observation,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// ServerApp-owned composition around the pinned CiAi read-only GitHub collectors.
/// The profile is supplied by host policy, while run identity is resolved from durable
/// dispatch state. Truncated discovery and ambiguous run attempts fail closed.
/// </summary>
public sealed class ServerAppCiAiProviderRunObserver : IServerAppCiAiProviderRunObserver
{
    private readonly HttpClient _httpClient;
    private readonly IServerAppCiAiGitHubCredentialProvider _credentials;
    private readonly CiWorkflowObserverProfile _profile;
    private readonly TimeProvider _timeProvider;

    public ServerAppCiAiProviderRunObserver(
        HttpClient httpClient,
        IServerAppCiAiGitHubCredentialProvider credentials,
        CiWorkflowObserverProfile profile,
        TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServerAppCiAiProviderRunObservation> ObserveAsync(
        ServerAppCiAiProviderRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();

        if (!string.Equals(_profile.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Host observer profile does not match the registered workflow path.");

        var token = await _credentials.GetReadTokenAsync(request.Repository, cancellationToken)
            .ConfigureAwait(false);
        if (token is not null && (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace)))
            throw new InvalidOperationException("GitHub credential provider returned an invalid read token.");

        var runCollector = new GitHubActionsWorkflowRunCollector(_httpClient, token);
        var runs = await runCollector.GetRunsForCommitAsync(
            request.Repository, request.ProviderHeadSha, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (runs.IsTruncated || runs.TotalCount != runs.Runs.Count)
            throw new InvalidDataException("Provider run discovery is incomplete; truncated run inventory cannot authorize evidence.");

        var matches = runs.Runs.Where(item =>
            item.Run.RunId == request.RunId && item.RunAttempt == request.RunAttempt).ToArray();
        if (matches.Length != 1)
            throw new InvalidDataException("Provider discovery did not return exactly one matching run ID and attempt.");

        var run = matches[0];
        if (!string.Equals(run.Run.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(run.Run.HeadSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(run.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(run.Event, request.EventName, StringComparison.Ordinal) ||
            !string.Equals(run.WorkflowRef, request.WorkflowRef, StringComparison.Ordinal) ||
            ((run.Event is "workflow_dispatch" or "push") &&
                !string.Equals(run.EventRef, request.EventRef, StringComparison.Ordinal)) ||
            (run.Event == "pull_request" && !run.PullRequestIdentitiesComplete))
            throw new UnauthorizedAccessException("Observed provider run does not match the host-bound repository, head, event, workflow, and ref identity.");

        var jobCollector = new GitHubActionsWorkflowJobCollector(_httpClient, token);
        var jobs = await jobCollector.GetJobsForAttemptAsync(
            request.Repository, request.RunId, request.RunAttempt, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (jobs.IsTruncated || jobs.TotalCount != jobs.Jobs.Count ||
            !string.Equals(jobs.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            jobs.RunId != request.RunId || jobs.RunAttempt != request.RunAttempt)
            throw new InvalidDataException("Provider job/step observation is incomplete or belongs to a different run attempt.");

        var artifactCollector = new GitHubActionsArtifactCollector(_httpClient, token);
        var provenanceArtifact = await artifactCollector.GetRequiredArtifactAsync(
            request.Repository,
            request.RunId,
            request.ProviderHeadSha,
            _profile.ProvenanceArtifactName(request.RunId, request.RunAttempt),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var testResultsArtifact = await artifactCollector.GetRequiredArtifactAsync(
            request.Repository,
            request.RunId,
            request.ProviderHeadSha,
            _profile.TestArtifactName(request.RunId, request.RunAttempt),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return new ServerAppCiAiProviderRunObservation(
            runs, run, jobs, provenanceArtifact, testResultsArtifact, _profile.Id,
            _timeProvider.GetUtcNow());
    }

    /// <summary>
    /// Downloads the two artifacts selected by a prior exact-run observation. Metadata identity
    /// and expiry are rechecked before any archive request; CiAi verifies archive size and digest.
    /// This method deliberately does not parse provenance, trust workflow bytes, or accept evidence.
    /// </summary>
    public async Task<ServerAppCiAiProviderArtifactArchives> DownloadObservedArtifactsAsync(
        ServerAppCiAiProviderRunRequest request,
        ServerAppCiAiProviderRunObservation observation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observation);
        request.Validate();

        if (!string.Equals(observation.ObserverProfileId, _profile.Id, StringComparison.Ordinal) ||
            observation.Run.Run.RunId != request.RunId ||
            observation.Run.RunAttempt != request.RunAttempt ||
            !string.Equals(observation.Run.Run.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(observation.Run.Run.HeadSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(observation.Run.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(observation.Run.Event, request.EventName, StringComparison.Ordinal) ||
            !string.Equals(observation.Run.WorkflowRef, request.WorkflowRef, StringComparison.Ordinal) ||
            ((observation.Run.Event is "workflow_dispatch" or "push") &&
                !string.Equals(observation.Run.EventRef, request.EventRef, StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("Artifact observation does not match the host-bound run request and observer profile.");

        ValidateArtifact(observation.ProvenanceArtifact,
            request, _profile.ProvenanceArtifactName(request.RunId, request.RunAttempt));
        ValidateArtifact(observation.TestResultsArtifact,
            request, _profile.TestArtifactName(request.RunId, request.RunAttempt));

        var token = await _credentials.GetReadTokenAsync(request.Repository, cancellationToken)
            .ConfigureAwait(false);
        if (token is not null && (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace)))
            throw new InvalidOperationException("GitHub credential provider returned an invalid read token.");

        var collector = new GitHubActionsArtifactCollector(_httpClient, token);
        var provenanceBytes = await collector.DownloadArchiveAsync(
            observation.ProvenanceArtifact, cancellationToken: cancellationToken).ConfigureAwait(false);
        var testResultsBytes = await collector.DownloadArchiveAsync(
            observation.TestResultsArtifact, cancellationToken: cancellationToken).ConfigureAwait(false);

        return new ServerAppCiAiProviderArtifactArchives(
            provenanceBytes,
            testResultsBytes,
            observation.ProvenanceArtifact.ArtifactId,
            observation.TestResultsArtifact.ArtifactId,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(provenanceBytes.Span)).ToLowerInvariant(),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(testResultsBytes.Span)).ToLowerInvariant());
    }

    private void ValidateArtifact(
        CiProviderArtifactObservation artifact,
        ServerAppCiAiProviderRunRequest request,
        string expectedName)
    {
        if (artifact.IsExpired || artifact.ExpiresAt <= _timeProvider.GetUtcNow() ||
            !string.Equals(artifact.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            artifact.RunId != request.RunId ||
            !string.Equals(artifact.HeadSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(artifact.ArtifactName, expectedName, StringComparison.Ordinal))
            throw new InvalidDataException("Observed provider artifact is expired or does not match the exact host-bound run and profile.");
    }

}

/// <summary>
/// Provider archives downloaded only after the metadata observer has selected exact artifacts.
/// Returned bytes have passed CiAi's provider size and SHA-256 checks, but are not yet provenance
/// evidence and must still be parsed and checked against host-owned workflow policy.
/// </summary>
public sealed record ServerAppCiAiProviderArtifactArchives(
    ReadOnlyMemory<byte> ProvenanceArchive,
    ReadOnlyMemory<byte> TestResultsArchive,
    long ProvenanceArtifactId,
    long TestResultsArtifactId,
    string ProvenanceArchiveSha256,
    string TestResultsArchiveSha256);

