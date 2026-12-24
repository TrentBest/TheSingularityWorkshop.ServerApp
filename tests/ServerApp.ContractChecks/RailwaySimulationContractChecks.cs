using ServerApp.Core;

internal static class RailwaySimulationContractChecks
{
    public static Task RunAsync()
    {
        var scenario = new RailwayScenarioIdentity(
            "model-railway", 1, "ho-table", 2, "main-loop", 3,
            "starter-consist", 1, "ho-electric-loco", "illustrative-ho-electric-v1");
        scenario.Validate();

        var admission = new RailwayCommandAdmission("session-1");
        var first = new RailwayControllerIntent("session-1", 1, "cmd-1", 0.4d, 0d, 1);
        Require(admission.TryAccept(first).Status == RailwayCommandAdmissionStatus.Accepted,
            "first sequential command must be accepted");
        Require(admission.TryAccept(first).Status == RailwayCommandAdmissionStatus.ExactRetry,
            "an identical retry must not advance the sequence");
        var changed = first with { Throttle = 0.8d };
        Require(admission.TryAccept(changed).Status == RailwayCommandAdmissionStatus.DuplicateConflict,
            "reusing an idempotency key with changed intent must conflict");
        Require(admission.TryAccept(first with { Sequence = 3, IdempotencyKey = "cmd-3" }).Status ==
                RailwayCommandAdmissionStatus.OutOfOrder,
            "sequence gaps must be rejected");
        Require(admission.TryAccept(first with { SessionId = "other-session", Sequence = 2,
                    IdempotencyKey = "cmd-2" }).Status == RailwayCommandAdmissionStatus.WrongSession,
            "commands for another session must be rejected");
        Require(admission.LastAcceptedSequence == 1,
            "rejected commands and retries must not advance the accepted sequence");

        var observation = new RailwayStepObservationEnvelope(
            "session-1", scenario, 1, 1d, 1, 0.25d, 0.5d, 3d,
            "Illustrative reduced-order parameters", RailwayPhysicsParameterMaturity.Illustrative,
            new string('b', 40), new string('a', 64), RailwayObservationAudience.Player);
        observation.Validate();

        (observation with { DistanceMetres = -0.01d, SpeedMetresPerSecond = -0.5d }).Validate();
        RequireInvalid(observation with { ParameterMaturity = (RailwayPhysicsParameterMaturity)99 },
            "unknown Physics parameter maturity must be rejected");
        RequireInvalid(observation with { PhysicsSourceRevision = "physics-development-sha" },
            "Physics source identity must be a full Git commit SHA");
        RequireInvalid(observation with { ObservationDigest = "not-a-digest" },
            "malformed observation digests must be rejected");
        RequireInvalid(observation with { ObservationDigest = null! },
            "missing observation digests must be rejected");
        RequireInvalid(observation with { ElectricalEnergyConsumedJoules = double.NaN },
            "non-finite energy must be rejected");

        Require(admission.TryAccept(new RailwayControllerIntent(
                "session-1", 2, "cmd-nan", double.NaN, 0d, 1)).Status ==
                RailwayCommandAdmissionStatus.Invalid,
            "non-finite throttle must be rejected");
        Require(admission.TryAccept(new RailwayControllerIntent(
                "session-1", 2, "cmd-direction", 0d, 0d, 2)).Status ==
                RailwayCommandAdmissionStatus.Invalid,
            "unsupported direction values must be rejected");

        var invalid = new RailwayControllerIntent("session-1", 2, "cmd-2", 1.1d, 0d, 1);
        Require(admission.TryAccept(invalid).Status == RailwayCommandAdmissionStatus.Invalid,
            "out-of-range throttle must be rejected");
        return Task.CompletedTask;
    }

    private static void RequireInvalid(RailwayStepObservationEnvelope observation, string message)
    {
        try
        {
            observation.Validate();
        }
        catch (ArgumentException)
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
