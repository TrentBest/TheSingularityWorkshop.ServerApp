using ServerApp.Core;
using ServerApp.Railway;
using TheSingularityWorkshop.Physics.Mechanics;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

var locomotive = new HoElectricTrainStepper.LocomotiveDefinition(
    "ho-loco-001", 0.08d, 0.006d, 12d, 0.0002d, 0.012d,
    12d, 0.78d, 1.2d, 0.3d, 0.002d, 0.000002d);
var consist = new HoElectricTrainStepper.Consist([]);
var scenario = new RailwayScenarioIdentity(
    "model-railway", 1, "ho-table", 1, "oval-main", 1,
    "starter-consist", 1, locomotive.Id, locomotive.ParameterSetId);
var intent = new RailwayControllerIntent("session-1", 1, "command-1", 0.5d, 0d, -1);
var adapter = new HoElectricTrainPhysicsAdapter();

var envelope = adapter.Advance(
    "session-1", scenario, 1, locomotive, consist,
    new HoElectricTrainStepper.TrainState(0, 0d, 0d, 0d, 0d, 0d),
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
    adapter.Advance("session-1", conflictingScenario, 1, locomotive, consist,
        new HoElectricTrainStepper.TrainState(0, 0d, 0d, 0d, 0d, 0d),
        intent, 12d, 1.2d, 0d, 0.02d, RailwayObservationAudience.Player);
    throw new InvalidOperationException("Adapter accepted a mismatched Physics parameter set.");
}
catch (ArgumentException) { }

try
{
    adapter.Advance("another-session", scenario, 1, locomotive, consist,
        new HoElectricTrainStepper.TrainState(0, 0d, 0d, 0d, 0d, 0d),
        intent, 12d, 1.2d, 0d, 0.02d, RailwayObservationAudience.Player);
    throw new InvalidOperationException("Adapter accepted an intent for another session.");
}
catch (ArgumentException) { }


var journalPath = Path.Combine(Path.GetTempPath(), $"railway-session-{Guid.NewGuid():N}.jsonl");
try
{
    await using (var journal = await RailwaySessionJournal.OpenAsync(journalPath))
    {
        await journal.AppendAcceptedIntentAsync(scenario, intent);
        await journal.AppendObservationAsync(envelope);
        Require(journal.Snapshot().Count == 2, "Journal did not retain accepted command and observation.");
    }

    // Simulate a process crash during the final append. Recovery must discard only this torn tail.
    await File.AppendAllTextAsync(journalPath, "{\"partial\":\"");
    await using (var recovered = await RailwaySessionJournal.OpenAsync(journalPath))
    {
        var restored = recovered.Snapshot();
        Require(restored.Count == 2, "Journal recovery did not preserve complete records.");
        Require(restored[0].Intent == intent, "Journal recovery did not restore the accepted intent.");
        Require(restored[1].Observation?.ObservationDigest == envelope.ObservationDigest,
            "Journal recovery did not restore Physics evidence.");

        var duplicateRejected = false;
        try { await recovered.AppendAcceptedIntentAsync(scenario, intent); }
        catch (InvalidOperationException) { duplicateRejected = true; }
        Require(duplicateRejected, "Journal accepted a duplicate idempotency key after recovery.");
    }
}
finally
{
    if (File.Exists(journalPath)) File.Delete(journalPath);
}


var session = new RailwaySimulationSession(
    "session-1", scenario, locomotive, consist,
    new HoElectricTrainStepper.TrainState(0, 0d, 0d, 0d, 0d, 0d),
    12d, 1.2d, 0d, 0.02d);

var firstCommand = session.TryAdvance(intent, RailwayObservationAudience.Player);
var firstObservation = firstCommand.Observation ??
    throw new InvalidOperationException("Session did not return its first Physics observation.");
Require(firstCommand.Status == RailwayCommandAdmissionStatus.Accepted,
    "Session did not accept its first controller intent.");
Require(session.CurrentState.StepIndex == 1, "Session did not commit exactly one Physics step.");

var exactRetry = session.TryAdvance(intent, RailwayObservationAudience.Referee);
Require(exactRetry.Status == RailwayCommandAdmissionStatus.ExactRetry,
    "Exact session retry was not recognized.");
Require(exactRetry.Observation?.ObservationDigest == firstObservation.ObservationDigest,
    "Exact retry did not return the original observation.");
Require(session.CurrentState.StepIndex == 1,
    "Exact retry advanced the Physics state more than once.");

var secondCommand = session.TryAdvance(
    new RailwayControllerIntent("session-1", 2, "command-2", 0.25d, 0d, -1),
    RailwayObservationAudience.Player);
Require(secondCommand.Status == RailwayCommandAdmissionStatus.Accepted &&
    secondCommand.Observation?.StepIndex == 2,
    "Second command did not produce the next monotonic Physics step.");
Require(Math.Abs(session.CurrentState.ElapsedTimeSeconds - 0.04d) < 1e-12d,
    "Session did not advance by its configured fixed timestep.");

var sequenceGap = session.TryAdvance(
    new RailwayControllerIntent("session-1", 4, "command-4", 0d, 0d, -1),
    RailwayObservationAudience.Player);
Require(sequenceGap.Status == RailwayCommandAdmissionStatus.OutOfOrder,
    "Session accepted a command sequence gap.");
Require(session.CurrentState.StepIndex == 2,
    "Rejected command changed authoritative Physics state.");

Console.WriteLine("ServerApp railway Physics session, adapter, and durable journal contracts passed.");
