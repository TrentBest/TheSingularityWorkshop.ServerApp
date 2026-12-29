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
    /// <summary>
    /// Maps only the authenticated, owner-bound read surface. Controller command
    /// routing remains separately gated and is not activated by this registration.
    /// </summary>
    public static IEndpointRouteBuilder MapServerAppRailwayObservations(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(
                "/api/railway/sessions/{sessionId}/observations",
                async (
                    string sessionId,
                    long? afterStepIndex,
                    int? limit,
                    HttpContext context,
                    RailwaySessionRegistry registry,
                    ServerAppOidcSettings authentication,
                    ServerAppOidcHumanProfileResolver humanProfiles,
                    CancellationToken cancellationToken) =>
                {
                    var human = await humanProfiles.ResolveAsync(context, cancellationToken).ConfigureAwait(false);
                    return await ReadObservationsAsync(
                        sessionId, afterStepIndex ?? -1, limit ?? 64, context.User, human?.ProfileId.Value,
                        registry, authentication, cancellationToken).ConfigureAwait(false);
                })
            .WithName("ReadRailwayObservations")
            .RequireAuthorization();

        return endpoints;
    }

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
                    var human = await humanProfiles.ResolveAsync(context, cancellationToken).ConfigureAwait(false);
                    return await ExecuteControllerCommandAsync(
                        sessionId, request, context.User, human?.ProfileId.Value,
                        registry, authentication, cancellationToken).ConfigureAwait(false);
                })
            .RequireAuthorization();

        return endpoints;
    }


    /// <summary>
    /// Executes the same authorization, owner-binding, request-validation, and durable
    /// admission path used by the HTTP endpoint. Exposed for host contract checks without
    /// opening a listener or mapping the route in production.
    /// </summary>
    public static async Task<IResult> ExecuteControllerCommandAsync(
        string sessionId,
        RailwayControllerCommandRequest request,
        System.Security.Claims.ClaimsPrincipal principal,
        Guid? resolvedProfileId,
        RailwaySessionRegistry registry,
        ServerAppOidcSettings authentication,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(authentication);

        if (!HasControllerScopes(principal, authentication) || resolvedProfileId is null)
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

        if (resolvedProfileId.Value != ownerProfileId)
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
    }

    /// <summary>
    /// Executes the authenticated, owner-bound read-only observation query used by a
    /// future HTTP GET route. The cursor and page size are bounded; no client state is
    /// accepted and this path cannot advance Physics.
    /// </summary>
    public static async Task<IResult> ReadObservationsAsync(
        string sessionId,
        long afterStepIndex,
        int limit,
        System.Security.Claims.ClaimsPrincipal principal,
        Guid? resolvedProfileId,
        RailwaySessionRegistry registry,
        ServerAppOidcSettings authentication,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(authentication);
        if (!HasReadScope(principal, authentication) || resolvedProfileId is null)
            return Results.Forbid();

        Guid ownerProfileId;
        try
        {
            ownerProfileId = await registry.GetOwnerProfileIdAsync(sessionId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (InvalidDataException) { return Results.NotFound(); }
        catch (FileNotFoundException) { return Results.NotFound(); }

        if (resolvedProfileId.Value != ownerProfileId)
            return Results.Forbid();
        if (afterStepIndex < -1 || limit is < 1 or > 128)
            return Results.BadRequest(new { error = "Observation cursor or page limit is outside the allowed range." });

        var observations = await registry.ReadObservationsAsync(
            sessionId, afterStepIndex, limit + 1, cancellationToken).ConfigureAwait(false);
        var hasMore = observations.Count > limit;
        var page = observations.Take(limit).ToArray();
        var nextAfterStepIndex = page.Length == 0 ? afterStepIndex : page[^1].StepIndex;
        return Results.Ok(new RailwayObservationPage(
            sessionId, nextAfterStepIndex, hasMore, page));
    }

    public static bool HasReadScope(
        System.Security.Claims.ClaimsPrincipal principal,
        ServerAppOidcSettings authentication)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(authentication);
        return HasScope(principal, authentication.HumanReadScope);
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

/// <summary>Stable cursor response for bounded read-only railway observation polling.</summary>
public sealed record RailwayObservationPage(
    string SessionId,
    long NextAfterStepIndex,
    bool HasMore,
    IReadOnlyList<RailwayStepObservationEnvelope> Observations);
