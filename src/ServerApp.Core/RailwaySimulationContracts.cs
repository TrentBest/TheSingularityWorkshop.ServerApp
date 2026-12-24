namespace ServerApp.Core;

/// <summary>
/// Immutable source identity for a railway session. Revisions pin the experience,
/// route, consist, and Physics parameter set used by the trusted host.
/// </summary>
public sealed record RailwayScenarioIdentity(
    string ExperienceId,
    long ExperienceRevision,
    string LayoutId,
    long LayoutRevision,
    string RouteId,
    long RouteRevision,
    string ConsistId,
    long ConsistRevision,
    string LocomotiveId,
    string ParameterSetId)
{
    public void Validate()
    {
        Required(ExperienceId, nameof(ExperienceId));
        Required(LayoutId, nameof(LayoutId));
        Required(RouteId, nameof(RouteId));
        Required(ConsistId, nameof(ConsistId));
        Required(LocomotiveId, nameof(LocomotiveId));
        Required(ParameterSetId, nameof(ParameterSetId));
        if (ExperienceRevision < 0 || LayoutRevision < 0 ||
            RouteRevision < 0 || ConsistRevision < 0)
            throw new ArgumentOutOfRangeException(nameof(ExperienceRevision),
                "Pinned source revisions cannot be negative.");
    }

    private static void Required(string value, string name) =>
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
}

/// <summary>
/// Browser/controller intent only. Deliberately contains no position, distance,
/// speed, elapsed-time, or other authoritative simulation state.
/// </summary>
public sealed record RailwayControllerIntent(
    string SessionId,
    long Sequence,
    string IdempotencyKey,
    double Throttle,
    double BrakeForceNewtons,
    int Direction)
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SessionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(IdempotencyKey);
        if (Sequence <= 0)
            throw new ArgumentOutOfRangeException(nameof(Sequence));
        if (!double.IsFinite(Throttle) || Throttle is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(Throttle));
        if (!double.IsFinite(BrakeForceNewtons) || BrakeForceNewtons < 0d)
            throw new ArgumentOutOfRangeException(nameof(BrakeForceNewtons));
        if (Direction is < -1 or > 1)
            throw new ArgumentOutOfRangeException(nameof(Direction));
    }
}

public enum RailwayCommandAdmissionStatus
{
    Accepted,
    ExactRetry,
    DuplicateConflict,
    OutOfOrder,
    WrongSession,
    Invalid
}

public sealed record RailwayCommandAdmissionResult(
    RailwayCommandAdmissionStatus Status,
    long LastAcceptedSequence)
{
    public bool WasAccepted => Status is RailwayCommandAdmissionStatus.Accepted
        or RailwayCommandAdmissionStatus.ExactRetry;
}

/// <summary>
/// Process-local command sequencing primitive. It is not durable storage or a
/// complete simulation session; a host must persist/recover this state before
/// using it as a production idempotency boundary.
/// </summary>
public sealed class RailwayCommandAdmission
{
    private readonly object _gate = new();
    private readonly string _sessionId;
    private readonly Dictionary<string, RailwayControllerIntent> _accepted =
        new(StringComparer.Ordinal);
    private long _lastAcceptedSequence;

    public RailwayCommandAdmission(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        _sessionId = sessionId;
    }

    public RailwayCommandAdmissionResult Preview(RailwayControllerIntent? intent)
    {
        if (intent is null)
            return new(RailwayCommandAdmissionStatus.Invalid, LastAcceptedSequence);

        try { intent.Validate(); }
        catch (ArgumentException)
        {
            return new(RailwayCommandAdmissionStatus.Invalid, LastAcceptedSequence);
        }

        lock (_gate) return EvaluateLocked(intent, commit: false);
    }

    public RailwayCommandAdmissionResult TryAccept(RailwayControllerIntent? intent)
    {
        if (intent is null)
            return new(RailwayCommandAdmissionStatus.Invalid, LastAcceptedSequence);

        try { intent.Validate(); }
        catch (ArgumentException)
        {
            return new(RailwayCommandAdmissionStatus.Invalid, LastAcceptedSequence);
        }

        lock (_gate) return EvaluateLocked(intent, commit: true);
    }

    private RailwayCommandAdmissionResult EvaluateLocked(RailwayControllerIntent intent, bool commit)
    {
        if (!string.Equals(intent.SessionId, _sessionId, StringComparison.Ordinal))
            return new(RailwayCommandAdmissionStatus.WrongSession, _lastAcceptedSequence);

        if (_accepted.TryGetValue(intent.IdempotencyKey, out var prior))
        {
            return new(prior == intent
                ? RailwayCommandAdmissionStatus.ExactRetry
                : RailwayCommandAdmissionStatus.DuplicateConflict, _lastAcceptedSequence);
        }

        if (intent.Sequence != _lastAcceptedSequence + 1)
            return new(RailwayCommandAdmissionStatus.OutOfOrder, _lastAcceptedSequence);

        if (commit)
        {
            _accepted.Add(intent.IdempotencyKey, intent);
            _lastAcceptedSequence = intent.Sequence;
        }

        return new(RailwayCommandAdmissionStatus.Accepted,
            commit ? _lastAcceptedSequence : checked(_lastAcceptedSequence + 1));
    }

    public long LastAcceptedSequence
    {
        get { lock (_gate) return _lastAcceptedSequence; }
    }
}

/// <summary>Audience classification for trusted, read-only simulation observations.</summary>
public enum RailwayPhysicsParameterMaturity
{
    Illustrative,
    Derived,
    Fitted,
    Validated
}

public enum RailwayObservationAudience
{
    Player,
    Crew,
    Referee
}

/// <summary>
/// Server-produced Physics observation envelope. Values are outputs, never accepted
/// from RailwayControllerIntent. Digest and source identity bind the evidence packet.
/// </summary>
public sealed record RailwayStepObservationEnvelope(
    string SessionId,
    RailwayScenarioIdentity Scenario,
    long StepIndex,
    double SimulationTimeSeconds,
    long AcceptedCommandSequence,
    double DistanceMetres,
    double SpeedMetresPerSecond,
    double ElectricalEnergyConsumedJoules,
    string ParameterProvenance,
    RailwayPhysicsParameterMaturity ParameterMaturity,
    string PhysicsSourceRevision,
    string ObservationDigest,
    RailwayObservationAudience Audience)
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SessionId);
        ArgumentNullException.ThrowIfNull(Scenario);
        Scenario.Validate();
        if (StepIndex < 0 || AcceptedCommandSequence < 0)
            throw new ArgumentOutOfRangeException(nameof(StepIndex));
        if (!double.IsFinite(SimulationTimeSeconds) || SimulationTimeSeconds < 0d ||
            !double.IsFinite(DistanceMetres) ||
            !double.IsFinite(SpeedMetresPerSecond) ||
            !double.IsFinite(ElectricalEnergyConsumedJoules) || ElectricalEnergyConsumedJoules < 0d)
            throw new ArgumentOutOfRangeException(nameof(SimulationTimeSeconds),
                "Observation values must be finite; elapsed time and energy must be non-negative; route distance and signed velocity may be negative.");
        ArgumentException.ThrowIfNullOrWhiteSpace(ParameterProvenance);
        if (!Enum.IsDefined(ParameterMaturity))
            throw new ArgumentOutOfRangeException(nameof(ParameterMaturity));
        ArgumentException.ThrowIfNullOrWhiteSpace(PhysicsSourceRevision);
        if (PhysicsSourceRevision.Length is not (40 or 64) || !PhysicsSourceRevision.All(Uri.IsHexDigit))
            throw new ArgumentException("Physics source revision must be a full hexadecimal Git commit SHA.", nameof(PhysicsSourceRevision));
        if (string.IsNullOrWhiteSpace(ObservationDigest) ||
            ObservationDigest.Length != 64 || !ObservationDigest.All(Uri.IsHexDigit))
            throw new ArgumentException("Observation digest must be a 64-character hexadecimal SHA-256 value.",
                nameof(ObservationDigest));
        if (!Enum.IsDefined(Audience))
            throw new ArgumentOutOfRangeException(nameof(Audience));
    }
}
