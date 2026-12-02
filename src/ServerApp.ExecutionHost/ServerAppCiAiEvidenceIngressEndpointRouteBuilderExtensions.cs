using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Authenticated HTTP ingress that connects the existing CiAi notice contract to ServerApp's
/// authoritative evidence lifecycle. Unlike the generic receipt-only adapter, this route
/// independently verifies the evidence and applies the result to the mapped durable task.
/// </summary>
public static class ServerAppCiAiEvidenceIngressEndpointRouteBuilderExtensions
{
    public const string DefaultRoute = CiAiArtifactIngressEndpointRouteBuilderExtensions.DefaultRoute;
    private const int MaximumNoticeBytes = 64 * 1024;

    /// <summary>
    /// Maps the first operational ADP evidence handoff. Authentication is request-scoped and
    /// supplied by ASP.NET Core; the host owns the provider observer, evidence stores, task lease,
    /// and maximum repair duration.
    /// </summary>
    public static void MapServerAppCiAiEvidenceIngress(
        this IEndpointRouteBuilder endpoints,
        ServerAppCiAiEvidenceHost evidenceHost,
        ServerAppAutonomousDevelopmentHost autonomousDevelopmentHost,
        TimeSpan maximumRepairDuration,
        string pattern = DefaultRoute)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(evidenceHost);
        ArgumentNullException.ThrowIfNull(autonomousDevelopmentHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        if (maximumRepairDuration <= TimeSpan.Zero || maximumRepairDuration > TimeSpan.FromDays(30))
            throw new ArgumentOutOfRangeException(nameof(maximumRepairDuration));

        endpoints.MapPost(pattern, async (
            HttpContext context,
            ICiAiArtifactNoticeAuthenticator requestAuthenticator,
            CancellationToken cancellationToken) =>
        {
            var contentType = context.Request.ContentType;
            if (contentType is null ||
                !string.Equals(contentType.Split(';', 2)[0].Trim(), "application/json",
                    StringComparison.OrdinalIgnoreCase))
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            if (context.Request.ContentLength is > MaximumNoticeBytes)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            byte[] body;
            try
            {
                body = await ReadBoundedBodyAsync(context.Request.Body, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            try
            {
                var requestId = ReadRequestId(body);
                var snapshot = await autonomousDevelopmentHost.AcceptAndApplyPublishedWorkflowEvidenceAsync(
                    evidenceHost,
                    requestId,
                    body,
                    requestAuthenticator,
                    maximumRepairDuration,
                    DateTimeOffset.UtcNow,
                    cancellationToken).ConfigureAwait(false);
                return Results.Json(snapshot, statusCode: StatusCodes.Status202Accepted);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }
            catch (KeyNotFoundException)
            {
                return Results.NotFound(new { error = "dispatch_mapping_not_found" });
            }
            catch (InvalidOperationException)
            {
                return Results.Conflict(new { error = "evidence_not_actionable_for_current_task_state" });
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidDataException or JsonException)
            {
                return Results.BadRequest(new { error = "invalid_workflow_evidence_notice" });
            }
        }).WithName("ServerAppAcceptAndApplyCiAiWorkflowEvidence").WithTags("ServerApp", "ADP", "CiAi");
    }

    private static string ReadRequestId(ReadOnlyMemory<byte> body)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions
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
        if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 128 ||
            requestId.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new FormatException("CiAi artifact-ready notice request identity is invalid.");
        return requestId;
    }

    private static async Task<byte[]> ReadBoundedBodyAsync(
        Stream body, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await body.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > MaximumNoticeBytes)
                throw new InvalidDataException("CiAi notice body exceeds the 64 KiB ingress limit.");
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        if (output.Length == 0)
            throw new FormatException("CiAi notice body cannot be empty.");
        return output.ToArray();
    }
}
