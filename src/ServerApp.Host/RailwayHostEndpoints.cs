using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ServerApp.Authentication;
using ServerApp.Core;
using ServerApp.Railway;

namespace ServerApp.Host;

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
                    ServerAppOidcHumanProfileResolver humanProfiles,
                    CancellationToken cancellationToken) =>
                {
                    if (!HasControllerScopes(context.User, authentication))
                        return Results.Forbid();

                    var human = await humanProfiles.ResolveAsync(context, cancellationToken).ConfigureAwait(false);
                    if (human is null)
                        return Results.Forbid();

                    Guid ownerProfileId;
                    try
                    {
                        ownerProfileId = await registry.GetOwnerProfileIdAsync(sessionId, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (InvalidDataException)
                    {
                        return Results.NotFound();
                    }
                    catch (FileNotFoundException)
                    {
                        return Results.NotFound();
                    }

                    if (human.ProfileId.Value != ownerProfileId)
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

    public static bool HasControllerScopes(
        System.Security.Claims.ClaimsPrincipal principal,
        ServerAppOidcSettings authentication)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(authentication);
        return HasScope(principal, authentication.HumanReadScope) &&
               HasScope(principal, authentication.HumanDecideScope);
    }

    private static bool HasScope(System.Security.Claims.ClaimsPrincipal principal, string requiredScope)
    {
        var scopes = principal.FindAll("scope").Concat(principal.FindAll("scp"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return scopes.Contains(requiredScope, StringComparer.Ordinal);
    }
}
