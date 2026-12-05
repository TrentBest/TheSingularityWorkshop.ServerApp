using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Host-approved inputs needed to persist a CiAi dispatch intent. The workflow definition SHA
/// must be independently read from the protected development ref before this request is built.
/// </summary>
public sealed record ServerAppCiAiDispatchMappingRequest(
    string RequestId,
    string OperationId,
    string IdempotencyKey,
    string TaskId,
    string CorrelationId,
    string Repository,
    string CandidateRef,
    string CandidateSha,
    string TrustedWorkflowSha,
    string ProviderIdentity,
    Uri ArtifactOrigin,
    Uri AcknowledgementDestination,
    string AcknowledgementAuthProfileId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string TrustedEventSha);

/// <summary>
/// Creates the immutable dispatch mapping from a trusted observer profile. Persist the returned
/// mapping with JsonlCiAiRequestTaskMappingJournal before dispatching the GitHub workflow.
/// </summary>
public static class ServerAppCiAiDispatchMappingFactory
{
    public static CiAiRequestTaskMapping Create(
        ServerAppCiAiDispatchMappingRequest request,
        CiWorkflowObserverProfile observerProfile)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observerProfile);
        if (string.IsNullOrWhiteSpace(observerProfile.WorkflowPath) ||
            string.IsNullOrWhiteSpace(observerProfile.RequiredJobKey) ||
            string.IsNullOrWhiteSpace(observerProfile.RequiredJobName) ||
            string.IsNullOrWhiteSpace(observerProfile.TestArtifactNameTemplate) ||
            string.IsNullOrWhiteSpace(observerProfile.ResolutionStepName) ||
            string.IsNullOrWhiteSpace(observerProfile.VerificationStepName))
            throw new InvalidOperationException(
                "CiAi dispatch profiles must bind the workflow, required job, source artifact, and both candidate checkout steps.");

        ArgumentNullException.ThrowIfNull(request.ArtifactOrigin);
        ArgumentNullException.ThrowIfNull(request.AcknowledgementDestination);
        if (request.TrustedEventSha is not { Length: 40 } ||
            !request.TrustedEventSha.All(Uri.IsHexDigit))
            throw new ArgumentException("The protected development event/head SHA must be independently observed before dispatch.", nameof(request));
        if (!IsHttpsOrigin(request.ArtifactOrigin))
            throw new ArgumentException("Artifact origin must be a credential-free HTTPS origin on port 443.", nameof(request));
        if (!IsHttpsEndpoint(request.AcknowledgementDestination))
            throw new ArgumentException("Acknowledgement destination must be a credential-free HTTPS endpoint on port 443.", nameof(request));

        return new CiAiRequestTaskMapping(
            CiAiRequestTaskMapping.CurrentSchemaVersion,
            request.RequestId,
            request.OperationId,
            request.IdempotencyKey,
            request.TaskId,
            request.CorrelationId,
            request.Repository,
            request.CandidateRef,
            request.CandidateSha,
            observerProfile.WorkflowPath,
            "refs/heads/development",
            request.TrustedWorkflowSha,
            observerProfile.RequiredJobName,
            observerProfile.ResolutionStepName,
            observerProfile.VerificationStepName,
            request.ProviderIdentity,
            request.ArtifactOrigin.AbsoluteUri,
            request.AcknowledgementDestination.AbsoluteUri,
            request.AcknowledgementAuthProfileId,
            request.CreatedAt,
            request.ExpiresAt,
            request.TrustedEventSha)
        {
            JobKey = observerProfile.RequiredJobKey,
            SourceArtifactName = observerProfile.TestArtifactNameTemplate
        }.Validate();
    }

    /// <summary>Creates the first raWWar pilot mapping from the registered built-in profile.</summary>
    public static CiAiRequestTaskMapping CreateRaWWar(ServerAppCiAiDispatchMappingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsSafeRaWWarCandidateRef(request.CandidateRef))
            throw new ArgumentException("raWWar candidates must use a safe isolated feature/adp/integration/work branch ref.", nameof(request));
        return Create(request, CiWorkflowObserverProfile.RaWWar);
    }

    private static bool IsSafeRaWWarCandidateRef(string? candidateRef)
    {
        if (string.IsNullOrWhiteSpace(candidateRef) ||
            !(candidateRef.StartsWith("refs/heads/feature/", StringComparison.Ordinal) ||
              candidateRef.StartsWith("refs/heads/adp/", StringComparison.Ordinal) ||
              candidateRef.StartsWith("refs/heads/integration/", StringComparison.Ordinal) ||
              candidateRef.StartsWith("refs/heads/work/", StringComparison.Ordinal)) ||
            candidateRef.Contains("..", StringComparison.Ordinal) ||
            candidateRef.Contains("//", StringComparison.Ordinal) ||
            candidateRef.EndsWith("/", StringComparison.Ordinal) ||
            candidateRef.Contains("@{", StringComparison.Ordinal) ||
            candidateRef.IndexOfAny(['~', '^', ':', '?', '*', '[', ']']) >= 0)
            return false;

        return candidateRef.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '/' or '.' or '_' or '-');
    }

    private static bool IsHttpsOrigin(Uri uri) =>
        uri.IsAbsoluteUri &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        uri.Port == 443 && uri.AbsolutePath == "/" &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment);

    private static bool IsHttpsEndpoint(Uri uri) =>
        uri.IsAbsoluteUri &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        uri.Port == 443 &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment);
}
