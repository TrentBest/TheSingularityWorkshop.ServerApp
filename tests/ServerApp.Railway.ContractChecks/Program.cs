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

Console.WriteLine("ServerApp railway Physics adapter contracts passed.");
