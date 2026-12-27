using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ServerApp.Authentication;
using ServerApp.Core;

namespace ServerApp.Railway;

/// <summary>
/// Browser-safe controller payload. Session identity comes from the route and observation
/// audience is assigned by the host; clients cannot submit authoritative train state.
/// </summary>
public sealed record RailwayControllerCommandRequest(
    long Sequence,
    string IdempotencyKey,
    double Throttle,
    double BrakeForceNewtons,
    int Direction)
{
    public RailwayControllerIntent ToIntent(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (sessionId.Length > 128)
            throw new ArgumentOutOfRangeException(nameof(sessionId), "Railway session identity exceeds 128 characters.");
        if (string.IsNullOrWhiteSpace(IdempotencyKey) || IdempotencyKey.Length > 256 ||
            IdempotencyKey.Any(char.IsControl))
            throw new ArgumentException("Idempotency key must be a bounded, non-empty token.", nameof(IdempotencyKey));

        var intent = new RailwayControllerIntent(
            sessionId, Sequence, IdempotencyKey, Throttle, BrakeForceNewtons, Direction);
        intent.Validate();
        return intent;
    }
}

/// <summary>
/// Authenticated HTTP boundary for intent-only railway control. The session registry
/// owns admission, durable writes, and Physics advancement; this endpoint only translates
/// a human player's bounded request into an intent.
/// </summary>
public static class RailwayHostEndpoints
{
    public static IEndpointRouteBuilder MapServerAppRailwayController(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(
                "/api/railway/sessions/{sessionId}/commands",
                async (
                    string sessionId,
                    RailwayControllerCommandRequest request,
                    HttpContext context,
                    RailwaySessionRegistry registry,
                    ServerAppOidcSettings authentication,
                    CancellationToken cancellationToken) =>
                {
                    if (!HasScope(context.User, authentication.HumanReadScope))
                        return Results.Forbid();

                    RailwayControllerIntent intent;
                    try
                    {
                        intent = request.ToIntent(sessionId);
                    }
                    catch (ArgumentException exception)
                    {
                        return Results.BadRequest(new { error = exception.Message });
                    }

                    var result = await registry.TryAdvanceAsync(
                        intent, RailwayObservationAudience.Player, cancellationToken).ConfigureAwait(false);

                    return result.Status switch
                    {
                        RailwayCommandAdmissionStatus.Accepted or RailwayCommandAdmissionStatus.ExactRetry =>
                            Results.Ok(result.Observation),
                        RailwayCommandAdmissionStatus.DuplicateConflict or RailwayCommandAdmissionStatus.OutOfOrder =>
                            Results.Conflict(new
                            {
                                error = "Controller command conflicts with the durable session sequence.",
                                status = result.Status.ToString()
                            }),
                        RailwayCommandAdmissionStatus.WrongSession =>
                            Results.BadRequest(new { error = "Controller command session identity is invalid." }),
                        _ => Results.BadRequest(new { error = "Controller command is invalid." })
                    };
                })
            .RequireAuthorization();

        return endpoints;
    }

    private static bool HasScope(System.Security.Claims.ClaimsPrincipal principal, string requiredScope)
    {
        var scopes = principal.FindAll("scope").Concat(principal.FindAll("scp"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return scopes.Contains(requiredScope, StringComparer.Ordinal);
    }
}
