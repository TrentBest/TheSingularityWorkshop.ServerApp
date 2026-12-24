using System.Security.Cryptography;
using System.Text.Json;
using ServerApp.Core;
using TheSingularityWorkshop.Physics.Mechanics;

namespace ServerApp.Railway;

/// <summary>
/// Thin ServerApp boundary over the pinned Physics solver. This adapter does not
/// own session durability, command admission, scheduling, or network transport.
/// </summary>
public sealed class HoElectricTrainPhysicsAdapter
{
    public const string PhysicsSourceRevision = "08e038d39de93a66b4dee4d9ac15cab4755383f7";

    public RailwayStepObservationEnvelope Advance(
        string sessionId,
        RailwayScenarioIdentity scenario,
        long acceptedCommandSequence,
        HoElectricTrainStepper.LocomotiveDefinition locomotive,
        HoElectricTrainStepper.Consist consist,
        HoElectricTrainStepper.TrainState state,
        RailwayControllerIntent intent,
        double supplyVoltageVolts,
        double supplyCurrentLimitAmperes,
        double gradeRadians,
        double deltaTimeSeconds,
        RailwayObservationAudience audience) =>
        AdvanceWithState(sessionId, scenario, acceptedCommandSequence, locomotive, consist, state,
            intent, supplyVoltageVolts, supplyCurrentLimitAmperes, gradeRadians, deltaTimeSeconds, audience)
            .Observation;

    public RailwayPhysicsAdvanceResult AdvanceWithState(
        string sessionId,
        RailwayScenarioIdentity scenario,
        long acceptedCommandSequence,
        HoElectricTrainStepper.LocomotiveDefinition locomotive,
        HoElectricTrainStepper.Consist consist,
        HoElectricTrainStepper.TrainState state,
        RailwayControllerIntent intent,
        double supplyVoltageVolts,
        double supplyCurrentLimitAmperes,
        double gradeRadians,
        double deltaTimeSeconds,
        RailwayObservationAudience audience,
        double gravitationalAccelerationMetresPerSecondSquared = RailwaySessionStart.DefaultGravity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(locomotive);
        ArgumentNullException.ThrowIfNull(consist);
        ArgumentNullException.ThrowIfNull(intent);
        scenario.Validate();
        intent.Validate();

        if (!string.Equals(intent.SessionId, sessionId, StringComparison.Ordinal))
            throw new ArgumentException("Controller intent belongs to a different session.", nameof(intent));
        if (acceptedCommandSequence < 0 || acceptedCommandSequence > intent.Sequence)
            throw new ArgumentOutOfRangeException(nameof(acceptedCommandSequence));
        if (!string.Equals(scenario.LocomotiveId, locomotive.Id, StringComparison.Ordinal))
            throw new ArgumentException("Locomotive identity does not match the pinned scenario.", nameof(locomotive));
        if (!string.Equals(scenario.ParameterSetId, locomotive.ParameterSetId, StringComparison.Ordinal))
            throw new ArgumentException("Physics parameter set does not match the pinned scenario.", nameof(locomotive));

        var observation = HoElectricTrainStepper.Advance(
            locomotive,
            consist,
            state,
            new HoElectricTrainStepper.ControllerCommand(
                intent.Throttle, intent.BrakeForceNewtons, intent.Direction),
            supplyVoltageVolts,
            supplyCurrentLimitAmperes,
            gradeRadians,
            deltaTimeSeconds,
            gravitationalAccelerationMetresPerSecondSquared);

        var evidence = new
        {
            sessionId,
            scenario,
            acceptedCommandSequence,
            physicsSourceRevision = PhysicsSourceRevision,
            observation
        };
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(evidence)));

        var envelope = new RailwayStepObservationEnvelope(
            sessionId,
            scenario,
            observation.State.StepIndex,
            observation.State.ElapsedTimeSeconds,
            acceptedCommandSequence,
            observation.State.DistanceMetres,
            observation.State.SpeedMetresPerSecond,
            observation.State.ElectricalEnergyConsumedJoules,
            observation.ParameterProvenance,
            (RailwayPhysicsParameterMaturity)observation.ParameterMaturity,
            PhysicsSourceRevision,
            digest,
            audience);
        envelope.Validate();
        return new RailwayPhysicsAdvanceResult(envelope, observation.State);
    }
}
