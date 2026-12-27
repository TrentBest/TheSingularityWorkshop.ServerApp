using System.Security.Cryptography;
using System.Text;

namespace ServerApp.Core;

/// <summary>Opaque domain aggregate identity. Scope is supplied by the trusted host, never by client claims.</summary>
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
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (value.Length > 256 || value.Any(char.IsControl))
            throw new ArgumentException("Aggregate identity components must be at most 256 characters and contain no control characters.", name);
        return value;
    }
}

/// <summary>A host-stamped dependency revision included in an immutable event envelope.</summary>
public sealed record AggregateDependencyRevision(string DependencyId, long Revision);

/// <summary>Immutable, domain-opaque event data supplied by the trusted domain adapter.</summary>
public sealed class AggregateEventDraft
{
    private readonly byte[] _payload;
    private readonly IReadOnlyList<AggregateDependencyRevision> _provenance;

    public AggregateEventDraft(
        string eventId,
        string eventType,
        string schemaId,
        int schemaVersion,
        DateTimeOffset occurredAtUtc,
        string actorReference,
        string? correlationId,
        string? causationId,
        IEnumerable<AggregateDependencyRevision>? provenance,
        ReadOnlySpan<byte> canonicalPayload)
    {
        EventId = Required(eventId, nameof(eventId));
        EventType = Required(eventType, nameof(eventType));
        SchemaId = Required(schemaId, nameof(schemaId));
        if (schemaVersion <= 0) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
        if (occurredAtUtc.Offset != TimeSpan.Zero) throw new ArgumentException("Occurrence time must be UTC.", nameof(occurredAtUtc));
        SchemaVersion = schemaVersion;
        OccurredAtUtc = occurredAtUtc;
        ActorReference = Required(actorReference, nameof(actorReference));
        CorrelationId = Optional(correlationId, nameof(correlationId));
        CausationId = Optional(causationId, nameof(causationId));
        var dependencies = (provenance ?? []).Select(x =>
        {
            ArgumentNullException.ThrowIfNull(x);
            if (x.Revision < 0) throw new ArgumentOutOfRangeException(nameof(provenance), "Dependency revisions cannot be negative.");
            return x with { DependencyId = Required(x.DependencyId, nameof(provenance)) };
        }).OrderBy(x => x.DependencyId, StringComparer.Ordinal).ToArray();
        if (dependencies.Select(x => x.DependencyId).Distinct(StringComparer.Ordinal).Count() != dependencies.Length)
            throw new ArgumentException("Provenance dependency identities must be unique.", nameof(provenance));
        _provenance = Array.AsReadOnly(dependencies);
        _payload = canonicalPayload.ToArray();
    }

    public string EventId { get; }
    public string EventType { get; }
    public string SchemaId { get; }
    public int SchemaVersion { get; }
    public DateTimeOffset OccurredAtUtc { get; }
    public string ActorReference { get; }
    public string? CorrelationId { get; }
    public string? CausationId { get; }
    public IReadOnlyList<AggregateDependencyRevision> Provenance => _provenance;
    public ReadOnlyMemory<byte> CanonicalPayload => _payload.ToArray();

    internal bool CanonicallyEquals(AggregateEventDraft other) =>
        EventId == other.EventId &&
        EventType == other.EventType &&
        SchemaId == other.SchemaId &&
        SchemaVersion == other.SchemaVersion &&
        OccurredAtUtc == other.OccurredAtUtc &&
        ActorReference == other.ActorReference &&
        CorrelationId == other.CorrelationId &&
        CausationId == other.CausationId &&
        _payload.AsSpan().SequenceEqual(other._payload) &&
        _provenance.SequenceEqual(other._provenance);

    private static string Required(string value, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (value.Length > 512 || value.Any(char.IsControl))
            throw new ArgumentException("Envelope values must be at most 512 characters and contain no control characters.", name);
        return value;
    }

    private static string? Optional(string? value, string name) =>
        value is null ? null : Required(value, name);
}

/// <summary>One atomic command. The store assigns the resulting revision and event ordinals.</summary>
public sealed class AggregateAppendCommand
{
    public AggregateAppendCommand(
        AggregateKey key,
        long expectedRevision,
        string idempotencyKey,
        IEnumerable<AggregateEventDraft> events)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (expectedRevision < 0) throw new ArgumentOutOfRangeException(nameof(expectedRevision));
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (idempotencyKey.Length > 256 || idempotencyKey.Any(char.IsControl))
            throw new ArgumentException("Idempotency keys must be at most 256 characters and contain no control characters.", nameof(idempotencyKey));
        ArgumentNullException.ThrowIfNull(events);
        var snapshot = events.Select(x => x ?? throw new ArgumentException("An event cannot be null.", nameof(events))).ToArray();
        if (snapshot.Length == 0) throw new ArgumentException("An append command must contain at least one event.", nameof(events));
        if (snapshot.Select(x => x.EventId).Distinct(StringComparer.Ordinal).Count() != snapshot.Length)
            throw new ArgumentException("Event IDs must be unique within an append command.", nameof(events));
        Key = key;
        ExpectedRevision = expectedRevision;
        IdempotencyKey = idempotencyKey;
        Events = Array.AsReadOnly(snapshot);
    }

    public AggregateKey Key { get; }
    public long ExpectedRevision { get; }
    public string IdempotencyKey { get; }
    public IReadOnlyList<AggregateEventDraft> Events { get; }

    /// <summary>Compares the complete immutable request, including host-stamped envelope metadata and payload bytes.</summary>
    public bool HasSameCanonicalRequest(AggregateAppendCommand other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Key == other.Key &&
               ExpectedRevision == other.ExpectedRevision &&
               IdempotencyKey == other.IdempotencyKey &&
               Events.Count == other.Events.Count &&
               Events.Zip(other.Events).All(pair => pair.First.CanonicallyEquals(pair.Second));
    }

    /// <summary>
    /// Computes the store-independent canonical SHA-256 fingerprint for this exact command.
    /// The versioned binary encoding binds aggregate identity, expected revision, idempotency key,
    /// ordered events, host metadata, dependency provenance, and canonical payload bytes.
    /// </summary>
    public byte[] ComputeCanonicalFingerprint()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(1); // Canonical command fingerprint encoding version.
            WriteString(writer, Key.Scope);
            WriteString(writer, Key.AggregateType);
            WriteString(writer, Key.AggregateId);
            writer.Write(ExpectedRevision);
            WriteString(writer, IdempotencyKey);
            writer.Write(Events.Count);
            foreach (var item in Events)
            {
                WriteString(writer, item.EventId);
                WriteString(writer, item.EventType);
                WriteString(writer, item.SchemaId);
                writer.Write(item.SchemaVersion);
                writer.Write(item.OccurredAtUtc.UtcDateTime.Ticks);
                WriteString(writer, item.ActorReference);
                WriteNullableString(writer, item.CorrelationId);
                WriteNullableString(writer, item.CausationId);
                writer.Write(item.Provenance.Count);
                foreach (var dependency in item.Provenance)
                {
                    WriteString(writer, dependency.DependencyId);
                    writer.Write(dependency.Revision);
                }
                var payload = item.CanonicalPayload.Span;
                writer.Write(payload.Length);
                writer.Write(payload);
            }
        }

        return SHA256.HashData(stream.ToArray());

        static void WriteString(BinaryWriter writer, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        static void WriteNullableString(BinaryWriter writer, string? value)
        {
            writer.Write(value is not null);
            if (value is not null) WriteString(writer, value);
        }
    }
}

/// <summary>Committed event with store-assigned aggregate revision and deterministic batch ordinal.</summary>
public sealed record AggregateEventRecord(
    AggregateEventDraft Event,
    long AggregateRevision,
    int Ordinal);

public sealed record AggregateReadResult(
    long Revision,
    int EventCount,
    AggregateSnapshotCheckpoint? Checkpoint = null,
    long EarliestRetainedEventRevision = 1);

public enum AggregateHistoryPageStatus
{
    Success,
    CursorExpired,
    CursorInvalid,
    RetentionGap
}

/// <summary>A bounded history page. A non-null continuation cursor resumes immediately after this page.</summary>
public sealed record AggregateHistoryPage(
    AggregateHistoryPageStatus Status,
    long Revision,
    long RetentionEpoch,
    IReadOnlyList<AggregateEventRecord> Events,
    string? NextCursor,
    long EarliestRetainedEventRevision = 1)
{
    public const int MaximumPageSize = 500;
}

public enum AggregateAppendStatus
{
    Committed,
    Replayed,
    RevisionConflict,
    IdempotencyConflict,
    DuplicateEventId,
    OutcomeUnknown
}

/// <summary>Stable receipt for one committed append. Replayed receipts preserve the original commit identity.</summary>
public sealed record AggregateCommitReceipt(
    AggregateKey Key,
    string IdempotencyKey,
    long CommittedRevision,
    string CommitId,
    IReadOnlyList<string> EventIds,
    bool WasReplayed);

public sealed record AggregateAppendResult(
    AggregateAppendStatus Status,
    AggregateCommitReceipt? Receipt,
    long CurrentRevision);

/// <summary>
/// Opaque event store. Implementations atomically append one whole command, assign one revision
/// to its batch, and make a successful append immediately visible to subsequent reads.
/// </summary>
public interface IAggregateStore
{
    ValueTask<AggregateReadResult> ReadAsync(AggregateKey key, CancellationToken cancellationToken = default);
    ValueTask<AggregateHistoryPage> ReadHistoryPageAsync(AggregateKey key, string? cursor, int pageSize, CancellationToken cancellationToken = default);
    ValueTask<AggregateAppendResult> AppendAsync(AggregateAppendCommand command, CancellationToken cancellationToken = default);
}

public enum AggregateAccessOperation { Read, ReadHistoryPage, Append }

/// <summary>Host policy boundary. The storage adapter never treats a scope string as authorization.</summary>
public interface IAggregateAuthorizationPolicy
{
    ValueTask<bool> IsAuthorizedAsync(
        string authenticatedPrincipalReference,
        AggregateKey key,
        AggregateAccessOperation operation,
        CancellationToken cancellationToken = default);
}

/// <summary>Host-facing authorization wrapper; every operation is authorized before storage is invoked.</summary>
public sealed class AuthorizedAggregateStore
{
    private readonly IAggregateStore _store;
    private readonly IAggregateAuthorizationPolicy _authorization;

    public AuthorizedAggregateStore(IAggregateStore store, IAggregateAuthorizationPolicy authorization)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
    }

    public async ValueTask<AggregateReadResult> ReadAsync(string principalReference, AggregateKey key, CancellationToken cancellationToken = default)
    {
        await AuthorizeAsync(principalReference, key, AggregateAccessOperation.Read, cancellationToken).ConfigureAwait(false);
        return await _store.ReadAsync(key, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<AggregateHistoryPage> ReadHistoryPageAsync(
        string principalReference,
        AggregateKey key,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await AuthorizeAsync(principalReference, key, AggregateAccessOperation.ReadHistoryPage, cancellationToken).ConfigureAwait(false);
        return await _store.ReadHistoryPageAsync(key, cursor, pageSize, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<AggregateAppendResult> AppendAsync(string principalReference, AggregateAppendCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await AuthorizeAsync(principalReference, command.Key, AggregateAccessOperation.Append, cancellationToken).ConfigureAwait(false);
        return await _store.AppendAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask AuthorizeAsync(string principalReference, AggregateKey key, AggregateAccessOperation operation, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(principalReference);
        ArgumentNullException.ThrowIfNull(key);
        if (!await _authorization.IsAuthorizedAsync(principalReference, key, operation, cancellationToken).ConfigureAwait(false))
            throw new UnauthorizedAccessException("The authenticated principal is not authorized for this aggregate operation.");
    }
}
