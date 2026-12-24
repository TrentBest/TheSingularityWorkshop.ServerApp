using ServerApp.Core;
using TheSingularityWorkshop.Physics.Mechanics;

namespace ServerApp.Railway;

/// <summary>
/// Physics result paired with the complete state needed for the next authoritative step.
/// </summary>
public sealed record RailwayPhysicsAdvanceResult(
    RailwayStepObservationEnvelope Observation,
    HoElectricTrainStepper.TrainState State);

/// <summary>
/// One process-local railway simulation session. It owns the train state, admits
/// controller intent in sequence, advances only through the pinned Physics solver,
/// and makes exact retries observationally idempotent. Durable recovery and
/// network transport remain host responsibilities outside this class.
/// </summary>
public sealed class RailwaySimulationSession
{
    private readonly object _gate = new();
    private readonly RailwayCommandAdmission _admission;
    private readonly HoElectricTrainPhysicsAdapter _physics;
    private readonly RailwayScenarioIdentity _scenario;
    private readonly HoElectricTrainStepper.LocomotiveDefinition _locomotive;
    private readonly HoElectricTrainStepper.Consist _consist;
    private readonly double _supplyVoltageVolts;
    private readonly double _supplyCurrentLimitAmperes;
    private readonly double _gradeRadians;
    private readonly double _fixedTimeStepSeconds;
    private readonly Dictionary<string, RailwayStepObservationEnvelope> _observationsByKey =
        new(StringComparer.Ordinal);
    private HoElectricTrainStepper.TrainState _state;
    private bool _faulted;

    public RailwaySimulationSession(
        string sessionId,
        RailwayScenarioIdentity scenario,
        HoElectricTrainStepper.LocomotiveDefinition locomotive,
        HoElectricTrainStepper.Consist consist,
        HoElectricTrainStepper.TrainState initialState,
        double supplyVoltageVolts,
        double supplyCurrentLimitAmperes,
        double gradeRadians,
        double fixedTimeStepSeconds,
        HoElectricTrainPhysicsAdapter? physics = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(locomotive);
        ArgumentNullException.ThrowIfNull(consist);
        scenario.Validate();
        locomotive.Validate();
        if (!initialState.IsValid)
            throw new ArgumentException("Initial Physics state must be finite and valid.", nameof(initialState));
        if (!string.Equals(scenario.LocomotiveId, locomotive.Id, StringComparison.Ordinal) ||
            !string.Equals(scenario.ParameterSetId, locomotive.ParameterSetId, StringComparison.Ordinal))
            throw new ArgumentException("Locomotive and parameter-set identities must match the pinned scenario.", nameof(locomotive));
        if (!double.IsFinite(supplyVoltageVolts) || supplyVoltageVolts < 0d)
            throw new ArgumentOutOfRangeException(nameof(supplyVoltageVolts));
        if (!double.IsFinite(supplyCurrentLimitAmperes) || supplyCurrentLimitAmperes < 0d)
            throw new ArgumentOutOfRangeException(nameof(supplyCurrentLimitAmperes));
        if (!double.IsFinite(gradeRadians) || Math.Abs(gradeRadians) > Math.PI / 4d)
            throw new ArgumentOutOfRangeException(nameof(gradeRadians));
        if (!double.IsFinite(fixedTimeStepSeconds) ||
            fixedTimeStepSeconds <= 0d || fixedTimeStepSeconds > 0.25d)
            throw new ArgumentOutOfRangeException(nameof(fixedTimeStepSeconds));

        SessionId = sessionId;
        _admission = new RailwayCommandAdmission(sessionId);
        _scenario = scenario;
        _locomotive = locomotive;
        _consist = consist;
        _state = initialState;
        _supplyVoltageVolts = supplyVoltageVolts;
        _supplyCurrentLimitAmperes = supplyCurrentLimitAmperes;
        _gradeRadians = gradeRadians;
        _fixedTimeStepSeconds = fixedTimeStepSeconds;
        _physics = physics ?? new HoElectricTrainPhysicsAdapter();
    }

    public string SessionId { get; }

    public HoElectricTrainStepper.TrainState CurrentState
    {
        get { lock (_gate) return _state; }
    }

    public long LastAcceptedCommandSequence => _admission.LastAcceptedSequence;

    public bool IsFaulted
    {
        get { lock (_gate) return _faulted; }
    }

    /// <summary>
    /// Applies one accepted controller intent and advances exactly one fixed
    /// Physics step. Audience is supplied by the trusted host, never by the intent.
    /// </summary>
    public RailwaySessionCommandResult TryAdvance(
        RailwayControllerIntent? intent,
        RailwayObservationAudience audience)
    {
        lock (_gate)
        {
            if (_faulted)
                throw new InvalidOperationException("Railway session is faulted and cannot accept more commands.");

            var admission = _admission.TryAccept(intent);
            if (!admission.WasAccepted)
                return new RailwaySessionCommandResult(admission.Status, null);

            if (admission.Status == RailwayCommandAdmissionStatus.ExactRetry)
            {
                if (intent is null || !_observationsByKey.TryGetValue(intent.IdempotencyKey, out var prior))
                {
                    _faulted = true;
                    throw new InvalidOperationException("Accepted retry has no matching committed observation.");
                }

                return new RailwaySessionCommandResult(RailwayCommandAdmissionStatus.ExactRetry, prior);
            }

            var acceptedIntent = intent ??
                throw new InvalidOperationException("Accepted command admission returned no intent.");

            try
            {
                var result = _physics.AdvanceWithState(
                    SessionId,
                    _scenario,
                    acceptedIntent.Sequence,
                    _locomotive,
                    _consist,
                    _state,
                    acceptedIntent,
                    _supplyVoltageVolts,
                    _supplyCurrentLimitAmperes,
                    _gradeRadians,
                    _fixedTimeStepSeconds,
                    audience);

                if (result.State.StepIndex != checked(_state.StepIndex + 1) ||
                    result.State.ElapsedTimeSeconds <= _state.ElapsedTimeSeconds ||
                    result.Observation.AcceptedCommandSequence != acceptedIntent.Sequence)
                    throw new InvalidOperationException("Physics output violated the session's monotonic step contract.");

                _state = result.State;
                _observationsByKey.Add(acceptedIntent.IdempotencyKey, result.Observation);
                return new RailwaySessionCommandResult(RailwayCommandAdmissionStatus.Accepted, result.Observation);
            }
            catch
            {
                // Admission is already recorded. Fail closed rather than risk
                // advancing from an ambiguous partially committed state.
                _faulted = true;
                throw;
            }
        }
    }
}

/// <summary>Admission outcome and, when committed, its immutable Physics observation.</summary>
public sealed record RailwaySessionCommandResult(
    RailwayCommandAdmissionStatus Status,
    RailwayStepObservationEnvelope? Observation)
{
    public bool WasAccepted => Status is RailwayCommandAdmissionStatus.Accepted
        or RailwayCommandAdmissionStatus.ExactRetry;
}
