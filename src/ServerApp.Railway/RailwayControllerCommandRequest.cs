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
