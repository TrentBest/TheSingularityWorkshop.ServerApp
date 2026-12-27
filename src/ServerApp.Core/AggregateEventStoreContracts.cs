using System.Collections.ObjectModel;
using System.Text;

namespace ServerApp.Core;

/// <summary>A domain-neutral identity for one aggregate within a trusted host scope.</summary>
public sealed record AggregateKey
{
    public AggregateKey(string scope, string aggregateType, string aggregateId)
    {
        Scope = Required(scope, nameof(scope));
        AggregateType = Required(aggregateType, nameof(aggregateType));
        AggregateId = Required(aggregateId, nameof(aggregateId));
    }

    public string Scope { get; }
    public string AggregateType { get; }
    public string AggregateId { get; }

    private static string Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Value is required.", name);
        return value.Trim();
    }
}

/// <summary>One immutable, host-stamped event proposed as part of an append command.</summary>
public sealed class AggregateEventDraft
{
    private readonly byte[] _payload;
    private readonly ReadOnlyDictionary<string, long> _dependencyRevisions;

    public AggregateEventDraft(
        string eventId,
        string eventType,
        string schemaId,
        int schemaVersion,
        DateTimeOffset occurredAtUtc,
        string actorReference,
        string correlationId,
        string? causationId,
        IReadOnlyDictionary<string, long>? dependencyRevisions,
        ReadOnlyMemory<byte> canonicalPayload)
    {
        EventId = Required(eventId, nameof(eventId));
        EventType = Required(eventType, nameof(eventType));
        SchemaId = Required(schemaId, nameof(schemaId));
        if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
        if (occurredAtUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Occurrence time must be UTC.", nameof(occurredAtUtc));
        SchemaVersion = schemaVersion;
        OccurredAtUtc = occurredAtUtc;
        ActorReference = Required(actorReference, nameof(actorReference));
        CorrelationId = Required(correlationId, nameof(correlationId));
        CausationId = string.IsNullOrWhiteSpace(causationId) ? null : causationId.Trim();
        var dependencies = new SortedDictionary<string, long>(StringComparer.Ordinal);
        if (dependencyRevisions is not null)
        {
            foreach (var pair in dependencyRevisions)
            {
                var key = Required(pair.Key, nameof(dependencyRevisions));
                if (pair.Value < 0) throw new ArgumentOutOfRangeException(nameof(dependencyRevisions));
                if (!dependencies.TryAdd(key, pair.Value))
                    throw new ArgumentException("Dependency keys must be unique.", nameof(dependencyRevisions));
            }
        }
        _dependencyRevisions = new ReadOnlyDictionary<string, long>(dependencies);
        _payload = canonicalPayload.ToArray();
    }

    public string EventId { get; }
    public string EventType { get; }
    public string SchemaId { get; }
    public int SchemaVersion { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public string ActorReference { get; }
    public string CorrelationId { get; }
    public string? CausationId { get; }
    public IReadOnlyDictionary<string, long> DependencyRevisions => _dependencyRevisions;
    public ReadOnlyMemory<byte> CanonicalPayload => _payload.ToArray();

    internal byte[] CopyPayload() => _payload.ToArray();

    private static string Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Value is required.", name);
        return value.Trim();
    }
}

/// <summary>One atomic command. All drafts commit at one resulting aggregate revision.</summary>
public sealed class AggregateAppendCommand
{
    public AggregateAppendCommand(
        AggregateKey key,
        string idempotencyKey,
        long expectedRevision,
        IEnumerable<AggregateEventDraft> events)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ArgumentException("An idempotency key is required.", nameof(idempotencyKey));
        if (expectedRevision < 0) throw new ArgumentOutOfRangeException(nameof(expectedRevision));
        IdempotencyKey = idempotencyKey.Trim();
        ExpectedRevision = expectedRevision;
        ArgumentNullException.ThrowIfNull(events);
        var snapshot = events.ToArray();
        if (snapshot.Length == 0) throw new ArgumentException("An append command cannot be empty.", nameof(events));
        if (snapshot.Any(item => item is null)) throw new ArgumentException("Events cannot contain null.", nameof(events));
        if (snapshot.Select(item => item.EventId).Distinct(StringComparer.Ordinal).Count() != snapshot.Length)
            throw new ArgumentException("Event IDs must be unique within a command.", nameof(events));
        Events = Array.AsReadOnly(snapshot);
    }

    public AggregateKey Key { get; }
    public string IdempotencyKey { get; }
    public long ExpectedRevision { get; }
    public IReadOnlyList<AggregateEventDraft> Events { get; }
}

/// <summary>An event after the host store assigns its aggregate revision and batch ordinal.</summary>
public sealed class AggregateEventEnvelope
{
    internal AggregateEventEnvelope(AggregateKey key, long revision, int ordinal, AggregateEventDraft draft)
    {
        Key = key;
        Revision = revision;
        Ordinal = ordinal;
        EventId = draft.EventId;
        EventType = draft.EventType;
        SchemaId = draft.SchemaId;
        SchemaVersion = draft.SchemaVersion;
        OccurredAtUtc = draft.OccurredAtUtc;
        ActorReference = draft.ActorReference;
        CorrelationId = draft.CorrelationId;
        CausationId = draft.CausationId;
        DependencyRevisions = draft.DependencyRevisions;
        _payload = draft.CopyPayload();
    }

    private readonly byte[] _payload;
    public AggregateKey Key { get; }
    public long Revision { get; }
    public int Ordinal { get; }
    public string EventId { get; }
    public string EventType { get; }
    public string SchemaId { get; }
    public int SchemaVersion { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public string ActorReference { get; }
    public string CorrelationId { get; }
    public string? CausationId { get; }
    public IReadOnlyDictionary<string, long> DependencyRevisions { get; }
    public ReadOnlyMemory<byte> CanonicalPayload => _payload.ToArray();
}

/// <summary>Receipt for the original commit or an exact replay of its idempotency key.</summary>
public sealed record AggregateCommitReceipt(
    AggregateKey Key,
    long CommittedRevision,
    string CommitIdentity,
    IReadOnlyList<string> EventIds,
    bool WasReplay);

public enum AggregateAppendStatus
{
    Committed,
    RevisionConflict,
    IdempotencyConflict,
    DuplicateEventId
}

public sealed record AggregateAppendResult(
    AggregateAppendStatus Status,
    long CurrentRevision,
    AggregateCommitReceipt? Receipt);

public interface IAggregateEventStore
{
    ValueTask<AggregateAppendResult> AppendAsync(
        AggregateAppendCommand command,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<AggregateEventEnvelope>> ReadAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Process-local contract adapter only. It is not durable, cross-process, or production authority.
/// The lock makes each append atomic within this instance.
/// </summary>
public sealed class InMemoryAggregateEventStore : IAggregateEventStore
{
    private sealed class AggregateState
    {
        public long Revision { get; set; }
        public List<AggregateEventEnvelope> Events { get; } = [];
        public HashSet<string> EventIds { get; } = new(StringComparer.Ordinal);
    }

    private sealed record IdempotencyRecord(byte[] Fingerprint, AggregateCommitReceipt Receipt);

    private readonly object _gate = new();
    private readonly Dictionary<AggregateKey, AggregateState> _aggregates = [];
    private readonly Dictionary<(AggregateKey Key, string IdempotencyKey), IdempotencyRecord> _receipts = [];

    public ValueTask<AggregateAppendResult> AppendAsync(
        AggregateAppendCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var fingerprint = Fingerprint(command);

        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var receiptKey = (command.Key, command.IdempotencyKey);

            // Receipt lookup deliberately precedes revision validation. A lost-response retry
            // remains valid even after later commands have advanced this aggregate.
            if (_receipts.TryGetValue(receiptKey, out var prior))
            {
                if (!prior.Fingerprint.AsSpan().SequenceEqual(fingerprint))
                    return ValueTask.FromResult(new AggregateAppendResult(
                        AggregateAppendStatus.IdempotencyConflict,
                        CurrentRevision(command.Key), null));

                var replay = prior.Receipt with { WasReplay = true };
                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.Committed, CurrentRevision(command.Key), replay));
            }

            var state = GetOrCreate(command.Key);
            if (state.Revision != command.ExpectedRevision)
                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.RevisionConflict, state.Revision, null));

            if (command.Events.Any(item => state.EventIds.Contains(item.EventId)))
                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.DuplicateEventId, state.Revision, null));

            var committedRevision = checked(state.Revision + 1);
            var envelopes = command.Events
                .Select((draft, ordinal) => new AggregateEventEnvelope(
                    command.Key, committedRevision, ordinal, draft))
                .ToArray();

            // All validation is complete before mutating state; batch publication is atomic.
            foreach (var envelope in envelopes)
            {
                state.Events.Add(envelope);
                state.EventIds.Add(envelope.EventId);
            }
            state.Revision = committedRevision;

            var receipt = new AggregateCommitReceipt(
                command.Key,
                committedRevision,
                $"{command.Key.Scope}/{command.Key.AggregateType}/{command.Key.AggregateId}:{committedRevision}:{command.IdempotencyKey}",
                Array.AsReadOnly(envelopes.Select(item => item.EventId).ToArray()),
                false);
            _receipts.Add(receiptKey, new IdempotencyRecord(fingerprint, receipt));

            return ValueTask.FromResult(new AggregateAppendResult(
                AggregateAppendStatus.Committed, state.Revision, receipt));
        }
    }

    public ValueTask<IReadOnlyList<AggregateEventEnvelope>> ReadAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<AggregateEventEnvelope> snapshot = _aggregates.TryGetValue(key, out var state)
                ? Array.AsReadOnly(state.Events.ToArray())
                : Array.Empty<AggregateEventEnvelope>();
            return ValueTask.FromResult(snapshot);
        }
    }

    private AggregateState GetOrCreate(AggregateKey key)
    {
        if (!_aggregates.TryGetValue(key, out var state))
        {
            state = new AggregateState();
            _aggregates.Add(key, state);
        }
        return state;
    }

    private long CurrentRevision(AggregateKey key) =>
        _aggregates.TryGetValue(key, out var state) ? state.Revision : 0;

    private static byte[] Fingerprint(AggregateAppendCommand command)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            Write(writer, command.Key.Scope);
            Write(writer, command.Key.AggregateType);
            Write(writer, command.Key.AggregateId);
            Write(writer, command.IdempotencyKey);
            writer.Write(command.ExpectedRevision);
            writer.Write(command.Events.Count);
            foreach (var item in command.Events)
            {
                Write(writer, item.EventId);
                Write(writer, item.EventType);
                Write(writer, item.SchemaId);
                writer.Write(item.SchemaVersion);
                writer.Write(item.OccurredAtUtc.UtcTicks);
                Write(writer, item.ActorReference);
                Write(writer, item.CorrelationId);
                Write(writer, item.CausationId ?? string.Empty);
                writer.Write(item.DependencyRevisions.Count);
                foreach (var dependency in item.DependencyRevisions.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    Write(writer, dependency.Key);
                    writer.Write(dependency.Value);
                }
                var payload = item.CopyPayload();
                writer.Write(payload.Length);
                writer.Write(payload);
            }
        }
        return System.Security.Cryptography.SHA256.HashData(stream.ToArray());
    }

    private static void Write(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }
}

public enum AggregateStoreOperation
{
    Read,
    Append
}

/// <summary>Host-owned authorization decision; storage scope is not itself authorization.</summary>
public interface IAggregateStoreAuthorizer
{
    ValueTask<bool> IsAuthorizedAsync(
        string principalReference,
        AggregateKey key,
        AggregateStoreOperation operation,
        CancellationToken cancellationToken = default);
}

/// <summary>Host boundary that authorizes each operation before touching the store.</summary>
public sealed class AuthorizedAggregateEventStore(
    IAggregateEventStore store,
    IAggregateStoreAuthorizer authorizer)
{
    public async ValueTask<AggregateAppendResult> AppendAsync(
        string principalReference,
        AggregateAppendCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await DemandAsync(principalReference, command.Key, AggregateStoreOperation.Append, cancellationToken);
        return await store.AppendAsync(command, cancellationToken);
    }

    public async ValueTask<IReadOnlyList<AggregateEventEnvelope>> ReadAsync(
        string principalReference,
        AggregateKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await DemandAsync(principalReference, key, AggregateStoreOperation.Read, cancellationToken);
        return await store.ReadAsync(key, cancellationToken);
    }

    private async ValueTask DemandAsync(
        string principalReference,
        AggregateKey key,
        AggregateStoreOperation operation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(principalReference))
            throw new UnauthorizedAccessException("A trusted principal reference is required.");
        if (!await authorizer.IsAuthorizedAsync(
                principalReference, key, operation, cancellationToken))
            throw new UnauthorizedAccessException("The host denied aggregate-store access.");
    }
}
