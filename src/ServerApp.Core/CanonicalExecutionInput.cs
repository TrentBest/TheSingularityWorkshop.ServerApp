using System.Security.Cryptography;
using System.Text;

namespace ServerApp.Core;

/// <summary>
/// Immutable, bounded input to one deterministic execution stream.
/// This is a canonical contract record, not a transport or persistence mechanism.
/// </summary>
public sealed record CanonicalExecutionInput
{
    public const int CurrentSchemaVersion = 1;
    public const int MaximumPayloadBytes = 65_536;

    public CanonicalExecutionInput(
        Guid inputId,
        string runId,
        string schedulerId,
        int schemaVersion,
        long sequence,
        long tick,
        int seed,
        string stateIdentity,
        string payload)
    {
        if (inputId == Guid.Empty)
            throw new ArgumentException("An input identifier is required.", nameof(inputId));
        RunId = RequireIdentifier(runId, nameof(runId));
        SchedulerId = RequireIdentifier(schedulerId, nameof(schedulerId));
        StateIdentity = RequireIdentifier(stateIdentity, nameof(stateIdentity));
        if (schemaVersion != CurrentSchemaVersion)
            throw new ArgumentOutOfRangeException(nameof(schemaVersion), "The execution-input schema is not supported.");
        if (sequence < 1)
            throw new ArgumentOutOfRangeException(nameof(sequence), "Sequence numbers begin at one.");
        if (tick < 0)
            throw new ArgumentOutOfRangeException(nameof(tick), "Ticks cannot be negative.");
        ArgumentNullException.ThrowIfNull(payload);
        if (Encoding.UTF8.GetByteCount(payload) > MaximumPayloadBytes)
            throw new ArgumentOutOfRangeException(nameof(payload), "Execution input payloads are limited to 64 KiB.");

        InputId = inputId;
        SchemaVersion = schemaVersion;
        Sequence = sequence;
        Tick = tick;
        Seed = seed;
        Payload = payload;
    }

    public Guid InputId { get; }
    public string RunId { get; }
    public string SchedulerId { get; }
    public int SchemaVersion { get; }
    public long Sequence { get; }
    public long Tick { get; }
    public int Seed { get; }
    public string StateIdentity { get; }
    public string Payload { get; }

    /// <summary>Returns a stable SHA-256 digest over all fields in a fixed binary order.</summary>
    public string ComputeDigest()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(InputId.ToByteArray());
            writer.Write(RunId);
            writer.Write(SchedulerId);
            writer.Write(SchemaVersion);
            writer.Write(Sequence);
            writer.Write(Tick);
            writer.Write(Seed);
            writer.Write(StateIdentity);
            writer.Write(Payload);
        }

        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static string RequireIdentifier(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > 128)
            throw new ArgumentOutOfRangeException(parameterName, "Identifiers are limited to 128 characters.");
        return normalized;
    }
}

public enum CanonicalExecutionInputDisposition
{
    Accepted,
    Duplicate
}

/// <summary>
/// Validates one ordered input stream. It is deliberately in-memory and single-process;
/// durable storage, transport, worker supervision, and leader fencing belong to host layers.
/// </summary>
public sealed class CanonicalExecutionInputStream
{
    private readonly string _runId;
    private readonly string _schedulerId;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, string> _digestsById = new();
    private readonly Dictionary<long, Guid> _idsBySequence = new();
    private long _lastSequence;
    private long _lastTick;

    public CanonicalExecutionInputStream(string runId, string schedulerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(schedulerId);
        _runId = runId.Trim();
        _schedulerId = schedulerId.Trim();
        if (_runId.Length > 128 || _schedulerId.Length > 128)
            throw new ArgumentOutOfRangeException(nameof(runId), "Stream identifiers are limited to 128 characters.");
    }

    public long LastSequence
    {
        get { lock (_gate) return _lastSequence; }
    }

    public long LastTick
    {
        get { lock (_gate) return _lastTick; }
    }

    public int AcceptedCount
    {
        get { lock (_gate) return _digestsById.Count; }
    }

    public CanonicalExecutionInputDisposition Accept(CanonicalExecutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!StringComparer.Ordinal.Equals(input.RunId, _runId))
            throw new InvalidOperationException("The input belongs to a different run.");
        if (!StringComparer.Ordinal.Equals(input.SchedulerId, _schedulerId))
            throw new InvalidOperationException("The input belongs to a different scheduler.");
        var digest = input.ComputeDigest();

        lock (_gate)
        {
            if (_digestsById.TryGetValue(input.InputId, out var existingDigest))
            {
                if (StringComparer.Ordinal.Equals(existingDigest, digest))
                    return CanonicalExecutionInputDisposition.Duplicate;
                throw new InvalidOperationException("An input ID was reused with different content.");
            }

            if (_idsBySequence.ContainsKey(input.Sequence))
                throw new InvalidOperationException("A sequence number was reused by a different input.");
            if (input.Sequence != checked(_lastSequence + 1))
                throw new InvalidOperationException("The input sequence contains a gap or is out of order.");
            if (_lastSequence > 0 && input.Tick < _lastTick)
                throw new InvalidOperationException("Execution ticks cannot move backwards.");

            _digestsById.Add(input.InputId, digest);
            _idsBySequence.Add(input.Sequence, input.InputId);
            _lastSequence = input.Sequence;
            _lastTick = input.Tick;
            return CanonicalExecutionInputDisposition.Accepted;
        }
    }
}
