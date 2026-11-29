using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Maps the authenticated CiAi producer notice/evidence path and human approval queue into
/// an ASP.NET Core host. This maps endpoints only; the application owns listener and deployment
/// configuration and must call UseAuthentication/UseAuthorization before mapping.
/// </summary>
public static class ServerAppAdpEndpointRouteBuilderExtensions
{
    public const string CiAiArtifactReadyRoute = "/api/v1/integrations/ciai/artifact-ready";
    private const int MaximumNoticeBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapServerAppAdpEndpoints(
        this IEndpointRouteBuilder endpoints,
        HumanApprovalQueueHost approvals,
        IHumanApprovalQueueAuthorizer approvalAuthorizer)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(approvalAuthorizer);

        endpoints.MapPost(CiAiArtifactReadyRoute, HandleCiAiArtifactReadyAsync)
            .WithName("ServerAppCiAiArtifactReady");
        approvals.MapEndpoints(endpoints, approvalAuthorizer);
        return endpoints;
    }

    private static async Task<IResult> HandleCiAiArtifactReadyAsync(
        HttpContext context,
        ServerAppCiAiEvidenceHost evidenceHost,
        ICiAiArtifactNoticeAuthenticator authenticator,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is long length && length > MaximumNoticeBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (context.Request.ContentType is null ||
            !context.Request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

        byte[] exactBody;
        try
        {
            exactBody = await ReadBoundedBodyAsync(context.Request.Body, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var receivedAt = DateTimeOffset.UtcNow;
        CiAiArtifactNoticeIngressResult receipt;
        try
        {
            // The receipt is durably recorded before nested artifact retrieval/verification.
            receipt = await evidenceHost.AcceptNoticeAsync(
                exactBody, authenticator, receivedAt, cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Unauthorized();
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (FormatException)
        {
            return Results.BadRequest();
        }
        catch (ArgumentException)
        {
            return Results.BadRequest();
        }
        catch (InvalidDataException)
        {
            return Results.BadRequest();
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict();
        }

        var acceptedRequest = receipt.ValidatedNotice.Request;
        try
        {
            var evidence = await evidenceHost.AcceptPublishedEvidenceAsync(
                exactBody, authenticator, receivedAt, cancellationToken).ConfigureAwait(false);
            return Results.Accepted(value: new
            {
                noticeReceiptAccepted = true,
                evidenceAccepted = true,
                requestId = evidence.Request.Mapping.RequestId,
                repository = evidence.Request.Mapping.Repository,
                candidateSha = evidence.Request.Mapping.CandidateSha,
                sourceRunId = evidence.Request.RunBinding?.RunId,
                sourceRunAttempt = evidence.Request.RunBinding?.RunAttempt,
                observedAt = evidence.ObservedAt
            });
        }
        catch (Exception exception) when (exception is
            UnauthorizedAccessException or HttpRequestException or InvalidDataException or
            InvalidOperationException or TimeoutException or ArgumentException or KeyNotFoundException or IOException)
        {
            // The notice receipt remains durable. A retry with the same body is idempotent;
            // packet acceptance is deliberately reported as a separate, still-unaccepted state.
            return Results.Accepted(value: new
            {
                noticeReceiptAccepted = true,
                evidenceAccepted = false,
                requestId = acceptedRequest.Mapping.RequestId,
                repository = acceptedRequest.Mapping.Repository,
                candidateSha = acceptedRequest.Mapping.CandidateSha,
                evidenceOutcome = "not_accepted"
            });
        }
    }

    private static async Task<byte[]> ReadBoundedBodyAsync(
        Stream body,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await body.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > MaximumNoticeBytes)
                throw new InvalidDataException("CiAi artifact notice exceeds the 64 KiB limit.");
            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
            throw new InvalidDataException("CiAi artifact notice body is empty.");
        return buffer.ToArray();
    }
}
