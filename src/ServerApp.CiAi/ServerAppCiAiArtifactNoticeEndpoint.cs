using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using ServerApp.Authentication;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

/// <summary>Wire receipt consumed by CiAi's execution.ciai-artifact-ingress.v1 sender.</summary>
public sealed record ServerAppCiAiArtifactIngressReceipt(
    string Contract,
    string ReceiptId,
    string NoticeId,
    string IdempotencyKey,
    string Outcome,
    DateTimeOffset AcceptedAt);

/// <summary>
/// Maps the bounded CiAi producer callback onto the host-owned notice receiver.
/// This endpoint acknowledges durable receipt only; it never accepts workflow evidence.
/// </summary>
public static class ServerAppCiAiArtifactNoticeEndpoint
{
    public const string Contract = "execution.ciai-artifact-ingress.v1";
    public const string DefaultRoute = "/api/v1/integrations/ciai/artifact-ready";
    public const int MaximumRequestBytes = 64 * 1024;

    /// <summary>
    /// Maps a producer-only endpoint. The host must separately configure authentication
    /// services, HTTPS termination, listener exposure, and durable receiver dependencies.
    /// </summary>
    public static IEndpointConventionBuilder MapServerAppCiAiArtifactNoticeReceiver(
        this IEndpointRouteBuilder endpoints,
        ServerAppCiAiArtifactNoticeReceiver receiver,
        string routePattern = DefaultRoute)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(receiver);
        ArgumentException.ThrowIfNullOrWhiteSpace(routePattern);

        return endpoints.MapPost(routePattern, async context =>
        {
            var mediaType = context.Request.GetTypedHeaders().ContentType;
            if (mediaType is null ||
                !string.Equals(mediaType.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase) ||
                (mediaType.Charset.HasValue &&
                 !string.Equals(mediaType.Charset.Value.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
                return;
            }

            if (context.Request.ContentLength is > MaximumRequestBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            await using var body = new MemoryStream();
            var buffer = new byte[8192];
            while (true)
            {
                var read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (body.Length + read > MaximumRequestBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }
                await body.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
            }

            if (body.Length == 0)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            try
            {
                var receipt = await receiver.ReceiveAsync(body.ToArray(), context.RequestAborted).ConfigureAwait(false);
                context.Response.StatusCode = receipt.Outcome switch
                {
                    CiAiArtifactNoticeReceiptOutcome.Accepted => StatusCodes.Status202Accepted,
                    CiAiArtifactNoticeReceiptOutcome.Duplicate => StatusCodes.Status200OK,
                    CiAiArtifactNoticeReceiptOutcome.Conflict => StatusCodes.Status409Conflict,
                    _ => StatusCodes.Status500InternalServerError
                };
                var response = new ServerAppCiAiArtifactIngressReceipt(
                    Contract,
                    receipt.ReceiptId,
                    receipt.NoticeId,
                    receipt.IdempotencyKey,
                    receipt.Outcome switch
                    {
                        CiAiArtifactNoticeReceiptOutcome.Accepted => "accepted",
                        CiAiArtifactNoticeReceiptOutcome.Duplicate => "duplicate",
                        _ => "conflict"
                    },
                    receipt.AcceptedAt);
                await context.Response.WriteAsJsonAsync(response, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            catch (InvalidDataException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
            }
            catch (InvalidOperationException)
            {
                // A notice cannot become actionable until the host has bound the exact provider run.
                context.Response.StatusCode = StatusCodes.Status409Conflict;
            }
        }).RequireAuthorization(new AuthorizeAttribute
        {
            AuthenticationSchemes = ServerAppAuthenticationSchemes.CiAiProducer
        });
    }
}
