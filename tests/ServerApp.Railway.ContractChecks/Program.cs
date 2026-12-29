using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ServerApp.Authentication;
using ServerApp.Host;
using ServerApp.Core;
using ServerApp.Railway;
using TheSingularityWorkshop.Physics.Mechanics;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static async Task ExpectFailure(Func<Task> action, string message)
{
    try { await action(); }
    catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or JsonException)
    {
        return;
    }
    throw new InvalidOperationException(message);
}

var locomotive = new HoElectricTrainStepper.LocomotiveDefinition(
    "ho-loco-001", 0.08d, 0.006d, 12d, 0.0002d, 0.012d,
    12d, 0.78d, 1.2d, 0.3d, 0.002d, 0.000002d);
var consist = new HoElectricTrainStepper.Consist([]);
var scenario = new RailwayScenarioIdentity(
    "model-railway", 1, "ho-table", 1, "oval-main", 1,
    "starter-consist", 1, locomotive.Id, locomotive.ParameterSetId);
var initialState = new HoElectricTrainStepper.TrainState(0, 0d, 0d, 0d, 0d, 0d);
var start = new RailwaySessionStart(
    RailwaySessionStart.CurrentSchemaVersion,
    "session-1",
    scenario,
    HoElectricTrainPhysicsAdapter.PhysicsSourceRevision,
    locomotive,
    consist.Cars.ToArray(),
    initialState,
    12d,
    1.2d,
    0d,
    0.02d,
    RailwaySessionStart.DefaultGravity)
{
    OwnerProfileId = Guid.NewGuid()
};
start.Validate();
var unownedSeedRejected = false;
try { (start with { OwnerProfileId = Guid.Empty }).Validate(); }
catch (InvalidDataException) { unownedSeedRejected = true; }
Require(unownedSeedRejected, "Railway session seed accepted a missing owner ProfileId.");

var browserRequest = new RailwayControllerCommandRequest(
    1, "browser-command-1", 0.4d, 125d, -1);
var browserIntent = browserRequest.ToIntent("session-1");
Require(browserIntent.SessionId == "session-1" && browserIntent.Sequence == 1 &&
    browserIntent.IdempotencyKey == "browser-command-1" &&
    browserIntent.Throttle == 0.4d && browserIntent.BrakeForceNewtons == 125d &&
    browserIntent.Direction == -1,
    "Browser command translation did not preserve the bounded intent-only payload.");
var oversizedKeyRejected = false;
try
{
    new RailwayControllerCommandRequest(1, new string('x', 257), 0d, 0d, 0)
        .ToIntent("session-1");
}
catch (ArgumentException) { oversizedKeyRejected = true; }
Require(oversizedKeyRejected, "Browser command translation accepted an oversized idempotency key.");
var oversizedSessionRejected = false;
try
{
    browserRequest.ToIntent(new string('s', 129));
}
catch (ArgumentException) { oversizedSessionRejected = true; }
Require(oversizedSessionRejected, "Browser command translation accepted an oversized session identity.");

var adapter = new HoElectricTrainPhysicsAdapter();
var intent = new RailwayControllerIntent("session-1", 1, "command-1", 0.5d, 0d, -1);
var envelope = adapter.Advance(
    "session-1", scenario, 1, locomotive, consist, initialState,
    intent, 12d, 1.2d, 0d, 0.02d, RailwayObservationAudience.Player);

envelope.Validate();
Require(envelope.StepIndex == 1, "Physics step index was not preserved.");
Require(envelope.DistanceMetres < 0d, "Reverse distance must remain signed.");
Require(envelope.SpeedMetresPerSecond < 0d, "Reverse speed must remain signed.");
Require(envelope.PhysicsSourceRevision == HoElectricTrainPhysicsAdapter.PhysicsSourceRevision,
    "Pinned Physics source revision was not preserved.");
Require(envelope.ParameterMaturity == RailwayPhysicsParameterMaturity.Illustrative,
    "Physics parameter maturity was not preserved.");
Require(envelope.ParameterProvenance.Contains("not manufacturer-calibrated", StringComparison.Ordinal),
    "Physics parameter provenance was not preserved.");
Require(envelope.ObservationDigest.Length == 64, "Observation digest must be SHA-256.");

var conflictingScenario = scenario with { ParameterSetId = "different-profile" };
try
{
    adapter.Advance("session-1", conflictingScenario, 1, locomotive, consist, initialState,
        intent, 12d, 1.2d, 0d, 0.02d, RailwayObservationAudience.Player);
    throw new InvalidOperationException("Adapter accepted a mismatched Physics parameter set.");
}
catch (ArgumentException) { }

try
{
    adapter.Advance("another-session", scenario, 1, locomotive, consist, initialState,
        intent, 12d, 1.2d, 0d, 0.02d, RailwayObservationAudience.Player);
    throw new InvalidOperationException("Adapter accepted an intent for another session.");
}
catch (ArgumentException) { }

var journalPath = Path.Combine(Path.GetTempPath(), $"railway-session-{Guid.NewGuid():N}.jsonl");
var divergencePath = Path.Combine(Path.GetTempPath(), $"railway-divergence-{Guid.NewGuid():N}.jsonl");
var corruptionPath = Path.Combine(Path.GetTempPath(), $"railway-corruption-{Guid.NewGuid():N}.jsonl");
var pendingPath = Path.Combine(Path.GetTempPath(), $"railway-pending-{Guid.NewGuid():N}.jsonl");
try
{
    await RailwaySessionStartStore.PersistAsync(journalPath, start);
    var session = new RailwaySimulationSession(start);
    await using (var journal = await RailwaySessionJournal.OpenAsync(journalPath))
    {
        await journal.AppendAcceptedIntentAsync(scenario, intent);
        var first = session.TryAdvance(intent, RailwayObservationAudience.Player);
        var firstObservation = first.Observation ??
            throw new InvalidOperationException("Session did not return its first Physics observation.");
        Require(first.Status == RailwayCommandAdmissionStatus.Accepted,
            "Session did not accept its first controller intent.");
        await journal.AppendObservationAsync(firstObservation);

        var secondIntent = new RailwayControllerIntent("session-1", 2, "command-2", 0.25d, 0d, -1);
        await journal.AppendAcceptedIntentAsync(scenario, secondIntent);
        var second = session.TryAdvance(secondIntent, RailwayObservationAudience.Player);
        var secondObservation = second.Observation ??
            throw new InvalidOperationException("Session did not return its second Physics observation.");
        Require(second.Status == RailwayCommandAdmissionStatus.Accepted && secondObservation.StepIndex == 2,
            "Second command did not produce the next monotonic Physics step.");
        await journal.AppendObservationAsync(secondObservation);

        Require(Math.Abs(session.CurrentState.ElapsedTimeSeconds - 0.04d) < 1e-12d,
            "Session did not advance by its configured fixed timestep.");
        Require(session.CurrentState.SpeedMetresPerSecond < 0d,
            "Reverse movement was not preserved in the authoritative session state.");
        Require(journal.Snapshot().Count == 4,
            "Journal did not retain two ordered command/observation pairs.");
    }

    await File.AppendAllTextAsync(journalPath, "{\"partial\":");
    await using (var recoveredJournal = await RailwaySessionJournal.OpenAsync(journalPath))
    {
        var restoredRecords = recoveredJournal.Snapshot();
        Require(restoredRecords.Count == 4, "Journal recovery did not preserve complete records.");
        Require(restoredRecords[0].Intent == intent, "Journal recovery did not restore the first accepted intent.");
        Require(restoredRecords[1].Observation?.ObservationDigest == envelope.ObservationDigest,
            "Journal recovery did not restore Physics evidence.");
    }

    var restored = await RailwaySessionRecovery.RestoreAsync(journalPath, "session-1");
    Require(restored.CurrentState == session.CurrentState,
        "Restart replay did not reconstruct the complete Physics integrator state.");
    Require(restored.LastAcceptedCommandSequence == 2,
        "Restart replay did not rebuild command admission state.");

    var exactRetry = restored.TryAdvance(intent, RailwayObservationAudience.Referee);
    Require(exactRetry.Status == RailwayCommandAdmissionStatus.ExactRetry,
        "Exact retry after restart was not recognized.");
    Require(exactRetry.Observation?.ObservationDigest == envelope.ObservationDigest,
        "Exact retry after restart did not return the original observation.");
    Require(restored.CurrentState.StepIndex == 2,
        "Exact retry after restart advanced the Physics state twice.");

    await using (var recoveredJournal = await RailwaySessionJournal.OpenAsync(journalPath))
    {
        var alteredRetry = intent with { Throttle = 0.75d };
        var conflictRejected = false;
        try { await recoveredJournal.AppendAcceptedIntentAsync(scenario, alteredRetry); }
        catch (InvalidOperationException) { conflictRejected = true; }
        Require(conflictRejected, "Journal accepted changed payload under a previously used idempotency key.");

        var thirdIntent = new RailwayControllerIntent("session-1", 3, "command-3", 0.1d, 0d, -1);
        await recoveredJournal.AppendAcceptedIntentAsync(scenario, thirdIntent);
        var third = restored.TryAdvance(thirdIntent, RailwayObservationAudience.Player);
        Require(third.Status == RailwayCommandAdmissionStatus.Accepted &&
            third.Observation?.StepIndex == 3,
            "Restored session did not continue from its recovered Physics state.");
        await recoveredJournal.AppendObservationAsync(third.Observation!);
    }

    await RailwaySessionStartStore.PersistAsync(divergencePath, start);
    await using (var divergenceJournal = await RailwaySessionJournal.OpenAsync(divergencePath))
    {
        await divergenceJournal.AppendAcceptedIntentAsync(scenario, intent);
        var divergenceSession = new RailwaySimulationSession(start);
        var actual = divergenceSession.TryAdvance(intent, RailwayObservationAudience.Player).Observation!;
        var tampered = actual with { ObservationDigest = new string('A', 64) };
        await divergenceJournal.AppendObservationAsync(tampered);
    }
    await ExpectFailure(
        async () => _ = await RailwaySessionRecovery.RestoreAsync(divergencePath, "session-1"),
        "Replay accepted a divergent observation digest.");

    // Simulate process death after the accepted-command flush and before its observation flush.
    await RailwaySessionStartStore.PersistAsync(pendingPath, start);
    await using (var pendingJournal = await RailwaySessionJournal.OpenAsync(pendingPath))
        await pendingJournal.AppendAcceptedIntentAsync(
            scenario, intent, RailwayObservationAudience.Player);

    var completedPending = await RailwaySessionRecovery.RestoreAsync(pendingPath, "session-1");
    Require(completedPending.CurrentState.StepIndex == 1,
        "Recovery did not complete the single durable pending command.");
    Require(completedPending.LastAcceptedCommandSequence == 1,
        "Recovery did not restore admission after completing the pending command.");
    await using (var completedJournal = await RailwaySessionJournal.OpenAsync(pendingPath))
    {
        var completedRecords = completedJournal.Snapshot();
        Require(completedRecords.Count == 2 &&
            completedRecords[1].Event == RailwaySessionJournalEvent.ObservationProduced,
            "Recovery did not durably append the missing observation.");
        Require(completedRecords[0].Audience == RailwayObservationAudience.Player &&
            completedRecords[1].Observation?.Audience == RailwayObservationAudience.Player,
            "Recovery did not preserve trusted host audience provenance.");
    }

    var restoredPendingAgain = await RailwaySessionRecovery.RestoreAsync(pendingPath, "session-1");
    Require(restoredPendingAgain.CurrentState == completedPending.CurrentState,
        "A second restart changed the recovered Physics state or replayed the pending step twice.");
    var pendingRetry = restoredPendingAgain.TryAdvance(intent, RailwayObservationAudience.Referee);
    Require(pendingRetry.Status == RailwayCommandAdmissionStatus.ExactRetry &&
        pendingRetry.Observation?.StepIndex == 1,
        "Recovered pending command did not remain idempotent after restart.");

    await File.WriteAllTextAsync(corruptionPath, "{not-json}\n");
    await ExpectFailure(
        async () =>
        {
            await using var ignored = await RailwaySessionJournal.OpenAsync(corruptionPath);
        },
        "Journal recovery accepted a complete malformed record.");
}
finally
{
    foreach (var path in new[] { journalPath, divergencePath, corruptionPath, pendingPath })
    {
        if (File.Exists(path)) File.Delete(path);
        var seedPath = RailwaySessionStartStore.GetPath(path);
        if (File.Exists(seedPath)) File.Delete(seedPath);
    }
}

var registryDirectory = Path.Combine(Path.GetTempPath(), $"railway-registry-{Guid.NewGuid():N}");
var registryStart = start with { SessionId = "registry-session" };
var registryIntent = intent with
{
    SessionId = "registry-session",
    Sequence = 1,
    IdempotencyKey = "registry-command-1"
};
var registryJournalPath = string.Empty;
try
{
    await using (var registry = new RailwaySessionRegistry(registryDirectory))
    {
        registryJournalPath = registry.GetJournalPath(registryStart.SessionId);
        await registry.CreateAsync(registryStart);
        Require(await registry.GetOwnerProfileIdAsync(registryStart.SessionId) == registryStart.OwnerProfileId,
            "Host registry did not return the immutable session owner from its durable seed.");
        var accepted = await registry.TryAdvanceAsync(registryIntent, RailwayObservationAudience.Player);
        Require(accepted.Status == RailwayCommandAdmissionStatus.Accepted &&
            accepted.Observation?.StepIndex == 1,
            "Host registry did not durably accept and advance the first command.");

        var retry = await registry.TryAdvanceAsync(registryIntent, RailwayObservationAudience.Referee);
        Require(retry.Status == RailwayCommandAdmissionStatus.ExactRetry &&
            retry.Observation == accepted.Observation,
            "Host registry did not return the original observation for an exact retry.");

    }

    Require((await File.ReadAllLinesAsync(registryJournalPath)).Length == 2,
        "Host registry did not persist exactly one command/observation pair for an exact retry.");

    await using (var restoredRegistry = new RailwaySessionRegistry(registryDirectory))
    {
        await restoredRegistry.RestoreAsync(registryStart.SessionId);
        var retryAfterRestart = await restoredRegistry.TryAdvanceAsync(
            registryIntent, RailwayObservationAudience.Crew);
        Require(retryAfterRestart.Status == RailwayCommandAdmissionStatus.ExactRetry &&
            retryAfterRestart.Observation?.StepIndex == 1,
            "Host registry did not restore exact retry behavior after restart.");

        var secondIntent = registryIntent with
        {
            Sequence = 2,
            IdempotencyKey = "registry-command-2",
            Throttle = 0.25d
        };
        var second = await restoredRegistry.TryAdvanceAsync(secondIntent, RailwayObservationAudience.Player);
        Require(second.Status == RailwayCommandAdmissionStatus.Accepted &&
            second.Observation?.StepIndex == 2,
            "Host registry did not continue the recovered Physics session.");
    }

    Require((await File.ReadAllLinesAsync(registryJournalPath)).Length == 4,
        "Host registry did not flush each accepted command and observation exactly once.");
}
finally
{
    if (Directory.Exists(registryDirectory))
        Directory.Delete(registryDirectory, recursive: true);
}


var endpointSettings = ServerAppOidcSettings.FromConfiguration(new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ServerApp:Authentication:Human:Authority"] = "https://human.example/",
        ["ServerApp:Authentication:Human:Audience"] = "serverapp-human",
        ["ServerApp:Authentication:Human:ReadScope"] = "serverapp:railway:read",
        ["ServerApp:Authentication:Human:DecideScope"] = "serverapp:railway:control",
        ["ServerApp:Authentication:Human:AllowedApproverProfileIds:0"] = Guid.NewGuid().ToString(),
        ["ServerApp:Authentication:Human:AllowedRepositories:0"] = "TrentBest/ServerApp",
        ["ServerApp:Authentication:CiAiProducer:Authority"] = "https://producer.example/",
        ["ServerApp:Authentication:CiAiProducer:Audience"] = "serverapp-producer",
        ["ServerApp:Authentication:CiAiProducer:Issuer"] = "https://producer.example/",
        ["ServerApp:Authentication:CiAiProducer:Subject"] = "ciai-service-principal",
        ["ServerApp:Authentication:CiAiProducer:Repository"] = "TrentBest/CiAi",
        ["ServerApp:Authentication:CiAiProducer:RepositoryClaim"] = "repository",
        ["ServerApp:Authentication:CiAiProducer:RequiredScope"] = "serverapp:artifact:publish",
        ["ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity"] = "ciai-production",
        ["ServerApp:Storage:ProfileIdentityBindingsDirectory"] = Path.Combine(Path.GetTempPath(), "serverapp-railway-contract-bindings")
    }).Build());
var endpointDirectory = Path.Combine(Path.GetTempPath(), $"railway-endpoint-{Guid.NewGuid():N}");
var endpointStart = start with { SessionId = "endpoint-session" };
var endpointOwner = endpointStart.OwnerProfileId;
var endpointPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[]
{
    new Claim("scope", endpointSettings.HumanReadScope + " " + endpointSettings.HumanDecideScope)
}, "contract-test"));
var readOnlyPrincipal = new ClaimsPrincipal(new ClaimsIdentity(new[]
{
    new Claim("scope", endpointSettings.HumanReadScope)
}, "contract-test"));
var anonymousPrincipal = new ClaimsPrincipal(new ClaimsIdentity());
try
{
    await using var endpointRegistry = new RailwaySessionRegistry(endpointDirectory);
    await endpointRegistry.CreateAsync(endpointStart);

    var unauthenticated = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId, browserRequest, anonymousPrincipal, null,
        endpointRegistry, endpointSettings);
    Require(unauthenticated is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult,
        "Unauthenticated railway command was not forbidden.");

    var missingDecisionScope = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId, browserRequest, readOnlyPrincipal, endpointOwner,
        endpointRegistry, endpointSettings);
    Require(missingDecisionScope is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult,
        "Read-only principal was allowed to control the railway.");

    var wrongOwner = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId, browserRequest, endpointPrincipal, Guid.NewGuid(),
        endpointRegistry, endpointSettings);
    Require(wrongOwner is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult,
        "A different Profiles identity was allowed to control the session.");

    var unknownSession = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        "unknown-endpoint-session", browserRequest, endpointPrincipal, endpointOwner,
        endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)unknownSession).StatusCode == StatusCodes.Status404NotFound,
        "An unknown railway session was not rejected as not found.");

    var malformedIntent = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId,
        new RailwayControllerCommandRequest(1, new string('x', 257), 0.2d, 0d, 1),
        endpointPrincipal, endpointOwner, endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)malformedIntent).StatusCode == StatusCodes.Status400BadRequest,
        "Malformed railway controller intent was not rejected.");

    var validOwner = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId,
        new RailwayControllerCommandRequest(1, "endpoint-command-1", 0.2d, 0d, 1),
        endpointPrincipal, endpointOwner, endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)validOwner).StatusCode == StatusCodes.Status200OK,
        "The authenticated owner with both scopes could not advance the railway session.");

    var ownerRetry = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId,
        new RailwayControllerCommandRequest(1, "endpoint-command-1", 0.2d, 0d, 1),
        endpointPrincipal, endpointOwner, endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)ownerRetry).StatusCode == StatusCodes.Status200OK,
        "An exact owner retry did not return the original accepted observation.");

    var secondOwnerCommand = await RailwayHostEndpoints.ExecuteControllerCommandAsync(
        endpointStart.SessionId,
        new RailwayControllerCommandRequest(2, "endpoint-command-2", 0.35d, 0d, 1),
        endpointPrincipal, endpointOwner, endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)secondOwnerCommand).StatusCode == StatusCodes.Status200OK,
        "The authenticated owner could not advance the next railway Physics step.");

    var readOnlyOwner = await RailwayHostEndpoints.ReadObservationsAsync(
        endpointStart.SessionId, -1, 1, readOnlyPrincipal, endpointOwner,
        endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)readOnlyOwner).StatusCode == StatusCodes.Status200OK,
        "The owner with read scope could not read railway observations.");
    var readPayload = (RailwayObservationPage)((Microsoft.AspNetCore.Http.HttpResults.Ok<RailwayObservationPage>)readOnlyOwner).Value!;
    Require(readPayload.Observations.Count == 1 &&
        readPayload.Observations[0].StepIndex == 1 &&
        readPayload.NextAfterStepIndex == 1 && readPayload.HasMore,
        "Read-only observation page did not report a real continuation after its bounded first page.");

    var continuationResult = await RailwayHostEndpoints.ReadObservationsAsync(
        endpointStart.SessionId, readPayload.NextAfterStepIndex, 1, readOnlyPrincipal, endpointOwner,
        endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)continuationResult).StatusCode == StatusCodes.Status200OK,
        "The read-only observation cursor could not retrieve its continuation page.");
    var continuationPage = (RailwayObservationPage)((Microsoft.AspNetCore.Http.HttpResults.Ok<RailwayObservationPage>)continuationResult).Value!;
    Require(continuationPage.Observations.Count == 1 &&
        continuationPage.Observations[0].StepIndex == 2 &&
        continuationPage.NextAfterStepIndex == 2 && !continuationPage.HasMore,
        "Read-only observation continuation duplicated, skipped, or misreported the final Physics step.");

    var wrongOwnerRead = await RailwayHostEndpoints.ReadObservationsAsync(
        endpointStart.SessionId, -1, 1, readOnlyPrincipal, Guid.NewGuid(),
        endpointRegistry, endpointSettings);
    Require(wrongOwnerRead is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult,
        "A different Profiles identity was allowed to read the railway session.");

    var invalidCursorRead = await RailwayHostEndpoints.ReadObservationsAsync(
        endpointStart.SessionId, -2, 1, readOnlyPrincipal, endpointOwner,
        endpointRegistry, endpointSettings);
    Require(((IStatusCodeHttpResult)invalidCursorRead).StatusCode == StatusCodes.Status400BadRequest,
        "An invalid railway observation cursor was not rejected.");

    var afterRead = await endpointRegistry.ReadObservationsAsync(endpointStart.SessionId, -1, 8);
    Require(afterRead.Count == 2 && afterRead[0].StepIndex == 1 && afterRead[1].StepIndex == 2,
        "Read-only polling changed, skipped, or duplicated authoritative Physics state.");
}
finally
{
    if (Directory.Exists(endpointDirectory))
        Directory.Delete(endpointDirectory, recursive: true);
}


// Prove the production host mapping registers exactly the authenticated GET read route.
var routeBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    EnvironmentName = "Development"
});
// Minimal-API binding classifies complex parameters as services only when the host
// service registry knows their types. These factories are never invoked: this test
// verifies route metadata, not request execution.
routeBuilder.Services.AddSingleton<RailwaySessionRegistry>(_ => throw new InvalidOperationException("Route metadata test must not resolve the railway registry."));
routeBuilder.Services.AddSingleton<ServerAppOidcSettings>(_ => throw new InvalidOperationException("Route metadata test must not resolve authentication settings."));
routeBuilder.Services.AddSingleton<ServerAppOidcHumanProfileResolver>(_ => throw new InvalidOperationException("Route metadata test must not resolve the Profiles resolver."));
await using (var routeApp = routeBuilder.Build())
{
    var endpointBuilder = new ContractEndpointRouteBuilder(routeApp.Services);
    endpointBuilder.MapServerAppRailwayObservations();
    var mappedRoute = endpointBuilder.DataSources
        .SelectMany(source => source.Endpoints)
        .OfType<RouteEndpoint>()
        .SingleOrDefault(endpoint => endpoint.RoutePattern.RawText ==
            "/api/railway/sessions/{sessionId}/observations");
    Require(mappedRoute is not null,
        "Production host did not register the railway observation GET route.");
    Require(mappedRoute!.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true,
        "Railway observation route was not registered as GET-only.");
    Require(mappedRoute.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0,
        "Railway observation route was registered without authorization metadata.");
}

Console.WriteLine("ServerApp railway Physics session, durable restart replay, owner-bound observation paging, and authenticated HTTP route registration contracts passed.");


// Minimal endpoint mapping can be inspected without starting a listener or relying
// on WebApplication's internal route collection implementation.
sealed class ContractEndpointRouteBuilder(IServiceProvider serviceProvider) : IEndpointRouteBuilder
{
    public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();
    public IServiceProvider ServiceProvider { get; } = serviceProvider;
    public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
}
