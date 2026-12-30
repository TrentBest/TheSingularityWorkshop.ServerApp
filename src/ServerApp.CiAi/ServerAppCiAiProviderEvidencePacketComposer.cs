using System.Security.Cryptography;
using TheSingularityWorkshop.CiAi;

namespace ServerApp.CiAi;

/// <summary>
/// Result of composing independently observed provider facts, validated V1 provenance,
/// and a host-evaluated protected-workflow decision. This is a packet candidate only:
/// it is not durably accepted, approved by a human, or applied to an Execution task.
/// </summary>
public sealed record ServerAppCiAiProviderEvidenceComposition(
    CiWorkflowProvenanceArtifactEvidence ProvenanceEvidence,
    CiWorkflowDefinitionTrustDecision WorkflowTrustDecision,
    ServerAppCiAiTestResultsEvidence TestResultsEvidence,
    CiWorkflowEvidencePacket Packet);

/// <summary>
/// Composes the pinned CiAi provenance/trust/packet primitives using only host-bound run
/// identity and independently supplied workflow/checkout facts. Network reads and durable
/// admission remain host responsibilities and are deliberately outside this pure boundary.
/// </summary>
public static class ServerAppCiAiProviderEvidencePacketComposer
{
    public static ServerAppCiAiProviderEvidenceComposition Compose(
        ServerAppCiAiProviderRunRequest request,
        ServerAppCiAiProviderRunObservation observation,
        ServerAppCiAiProviderArtifactArchives archives,
        CiWorkflowObserverProfile profile,
        string expectedEventSha,
        string expectedCheckoutRef,
        string expectedCheckoutSha,
        string expectedWorkflowSha,
        string approvedProtectedRef,
        string approvedProtectedRevisionSha,
        ReadOnlyMemory<byte> workflowBytesAtRunRevision,
        ReadOnlyMemory<byte> workflowBytesAtApprovedRevision,
        CiProviderPullRequestObservation? expectedPullRequest = null,
        CiPullRequestProviderIdentity? pullRequestIdentity = null,
        CiWorkflowCandidateCheckoutEvidence? candidateCheckoutEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(archives);
        ArgumentNullException.ThrowIfNull(profile);
        request.Validate();

        if (!string.Equals(observation.ObserverProfileId, profile.Id, StringComparison.Ordinal) ||
            !string.Equals(profile.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal) ||
            observation.Run.Run.RunId != request.RunId ||
            observation.Run.RunAttempt != request.RunAttempt ||
            !string.Equals(observation.Run.Run.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(observation.Run.Run.HeadSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(observation.Run.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(observation.Run.Event, request.EventName, StringComparison.Ordinal) ||
            !string.Equals(observation.Run.WorkflowRef, request.WorkflowRef, StringComparison.Ordinal) ||
            ((observation.Run.Event is "workflow_dispatch" or "push") &&
                !string.Equals(observation.Run.EventRef, request.EventRef, StringComparison.Ordinal)))
            throw new UnauthorizedAccessException("Evidence composition inputs do not match the host-bound run request and observer profile.");

        ValidateObservedArtifact(
            observation.ProvenanceArtifact,
            request,
            profile.ProvenanceArtifactName(request.RunId, request.RunAttempt));
        ValidateObservedArtifact(
            observation.TestResultsArtifact,
            request,
            profile.TestArtifactName(request.RunId, request.RunAttempt));
        ValidateArchiveBinding(
            archives.ProvenanceArchive,
            archives.ProvenanceArchiveSha256,
            archives.ProvenanceArtifactId,
            observation.ProvenanceArtifact.ArtifactId);
        ValidateArchiveBinding(
            archives.TestResultsArchive,
            archives.TestResultsArchiveSha256,
            archives.TestResultsArtifactId,
            observation.TestResultsArtifact.ArtifactId);

        var testResults = ServerAppCiAiTrxArtifactReader.Read(
            archives.TestResultsArchive,
            profile,
            archives.TestResultsArchiveSha256);
        if (!testResults.IsSuccessful)
            throw new InvalidDataException("Profile-bound TRX evidence does not report a complete all-passed test run.");

        if (request.EventName == "pull_request")
        {
            if (expectedPullRequest is null || pullRequestIdentity is null ||
                !observation.Run.PullRequestIdentitiesComplete)
                throw new InvalidDataException("Pull-request evidence requires complete independent provider head/base facts and a separately verified merge identity.");

            var matchingPullRequests = observation.Run.PullRequestIdentities
                .Where(item => item.Number == expectedPullRequest.Number)
                .ToArray();
            if (matchingPullRequests.Length != 1 ||
                !SamePullRequest(matchingPullRequests[0], expectedPullRequest))
                throw new InvalidDataException("Expected pull-request identity does not match the exact provider run observation.");
        }
        else if (expectedPullRequest is not null || pullRequestIdentity is not null)
        {
            throw new InvalidDataException("Pull-request identities cannot be attached to a non-pull-request workflow run.");
        }

        var separateCandidateCheckout =
            !string.Equals(expectedCheckoutRef, request.EventRef, StringComparison.Ordinal) ||
            !string.Equals(expectedCheckoutSha, expectedEventSha, StringComparison.OrdinalIgnoreCase);
        if (separateCandidateCheckout && candidateCheckoutEvidence is null)
            throw new InvalidDataException("A checkout distinct from the workflow event requires explicit candidate-checkout evidence.");
        if (!separateCandidateCheckout && candidateCheckoutEvidence is not null &&
            (!string.Equals(candidateCheckoutEvidence.CandidateRef, expectedCheckoutRef, StringComparison.Ordinal) ||
             !string.Equals(candidateCheckoutEvidence.CandidateSha, expectedCheckoutSha, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Candidate-checkout evidence does not identify the expected checkout ref and SHA.");

        var provenance = CiWorkflowProvenanceArtifactReader.Read(
            archives.ProvenanceArchive,
            observation.ProvenanceArtifact,
            profile,
            request.Repository,
            request.RunId,
            request.RunAttempt,
            request.ProviderHeadSha,
            expectedEventSha,
            expectedCheckoutRef,
            expectedCheckoutSha,
            request.WorkflowRef,
            expectedWorkflowSha,
            request.EventName,
            request.EventRef,
            expectedPullRequest);

        var trustPolicy = new CiWorkflowDefinitionTrustPolicy(
            request.Repository,
            request.WorkflowPath,
            approvedProtectedRef,
            approvedProtectedRevisionSha);
        var trustDecision = trustPolicy.Evaluate(
            provenance.Provenance,
            workflowBytesAtRunRevision,
            workflowBytesAtApprovedRevision);

        var packet = CiWorkflowEvidencePacket.FromCollections(
            observation.RunCollection,
            observation.JobCollection,
            request.RunId,
            request.RunAttempt,
            observation.ObservedAt,
            provenance.Provenance,
            trustDecision,
            candidateCheckoutEvidence,
            pullRequestIdentity: pullRequestIdentity)
            .WithRequiredChecks(new[]
            {
                new CiWorkflowRequiredCheckBinding(profile.RequiredJobKey, profile.RequiredJobName)
            });

        return new ServerAppCiAiProviderEvidenceComposition(provenance, trustDecision, testResults, packet);
    }

    private static void ValidateObservedArtifact(
        CiProviderArtifactObservation artifact,
        ServerAppCiAiProviderRunRequest request,
        string expectedName)
    {
        if (artifact.IsExpired || artifact.ExpiresAt <= DateTimeOffset.UtcNow ||
            !string.Equals(artifact.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            artifact.RunId != request.RunId ||
            !string.Equals(artifact.HeadSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(artifact.ArtifactName, expectedName, StringComparison.Ordinal))
            throw new InvalidDataException("Provider artifact is expired or does not match the exact host-bound run and profile.");
    }

    private static void ValidateArchiveBinding(
        ReadOnlyMemory<byte> archive,
        string expectedSha256,
        long returnedArtifactId,
        long observedArtifactId)
    {
        if (archive.IsEmpty || returnedArtifactId <= 0 || returnedArtifactId != observedArtifactId ||
            expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("Downloaded archive is empty or its artifact identity/digest metadata is invalid.");

        var actual = Convert.ToHexString(SHA256.HashData(archive.Span)).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actual),
            Convert.FromHexString(expectedSha256)))
            throw new InvalidDataException("Downloaded archive bytes do not match the recorded local SHA-256 digest.");
    }

    private static bool SamePullRequest(
        CiProviderPullRequestObservation left,
        CiProviderPullRequestObservation right) =>
        left.Number == right.Number &&
        string.Equals(left.HeadRef, right.HeadRef, StringComparison.Ordinal) &&
        string.Equals(left.HeadSha, right.HeadSha, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.BaseRef, right.BaseRef, StringComparison.Ordinal) &&
        string.Equals(left.BaseSha, right.BaseSha, StringComparison.OrdinalIgnoreCase);
}
