using System.Security.Cryptography;
using System.Text;

namespace ServerApp.Core;

/// <summary>
/// Process-local contract adapter only. It is not durable, cross-process, or production authority.
/// All state transitions are serialized within this instance.
/// </summary>
public sealed class InMemoryAggregateStore : IAggregateStore
{
    private sealed class AggregateState
    {
        public long Revision { get; set; }
        public List<AggregateEventRecord> Events { get; } = [];
        public HashSet<string> EventIds { get; } = new(StringComparer.Ordinal);
    }

    private sealed record IdempotencyRecord(AggregateAppendCommand Command, AggregateCommitReceipt Receipt);

    private const long RetentionEpoch = 1;
    private readonly AggregateHistoryCursorCodec _cursorCodec;
    private readonly object _gate = new();
    private readonly Dictionary<AggregateKey, AggregateState> _aggregates = [];
    private readonly Dictionary<(AggregateKey Key, string IdempotencyKey), IdempotencyRecord> _receipts = [];

    public InMemoryAggregateStore(TimeProvider? timeProvider = null) =>
        _cursorCodec = new AggregateHistoryCursorCodec(timeProvider);

    public ValueTask<AggregateReadResult> ReadAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_aggregates.TryGetValue(key, out var state))
                return ValueTask.FromResult(new AggregateReadResult(0, Array.Empty<AggregateEventRecord>()));

            IReadOnlyList<AggregateEventRecord> snapshot = Array.AsReadOnly(state.Events.ToArray());
            return ValueTask.FromResult(new AggregateReadResult(state.Revision, snapshot));
        }
    }

    public ValueTask<IReadOnlyList<AggregateEventRecord>> ReadHistoryAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<AggregateEventRecord> snapshot = _aggregates.TryGetValue(key, out var state)
                ? Array.AsReadOnly(state.Events.ToArray())
                : Array.Empty<AggregateEventRecord>();
            return ValueTask.FromResult(snapshot);
        }
    }

    public ValueTask<AggregateHistoryPage> ReadHistoryPageAsync(
        AggregateKey key,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (pageSize < 1 || pageSize > AggregateHistoryPage.MaximumPageSize)
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = _aggregates.TryGetValue(key, out var existing)
                ? existing
                : new AggregateState();
            long startIndex = 0;
            if (cursor is not null)
            {
                var cursorStatus = _cursorCodec.TryRead(cursor, key, RetentionEpoch, out startIndex);
                if (cursorStatus != AggregateHistoryPageStatus.Success)
                    return ValueTask.FromResult(new AggregateHistoryPage(
                        cursorStatus, state.Revision, RetentionEpoch,
                        Array.Empty<AggregateEventRecord>(), null));
            }

            if (startIndex > state.Events.Count)
                return ValueTask.FromResult(new AggregateHistoryPage(
                    AggregateHistoryPageStatus.CursorInvalid, state.Revision, RetentionEpoch,
                    Array.Empty<AggregateEventRecord>(), null));

            var count = Math.Min(pageSize, state.Events.Count - (int)startIndex);
            var pageEvents = Array.AsReadOnly(state.Events.Skip((int)startIndex).Take(count).ToArray());
            var nextIndex = startIndex + count;
            var nextCursor = nextIndex < state.Events.Count
                ? _cursorCodec.Create(key, nextIndex, RetentionEpoch)
                : null;
            return ValueTask.FromResult(new AggregateHistoryPage(
                AggregateHistoryPageStatus.Success, state.Revision, RetentionEpoch,
                pageEvents, nextCursor));
        }
    }

    public ValueTask<AggregateAppendResult> AppendAsync(
        AggregateAppendCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var receiptKey = (command.Key, command.IdempotencyKey);

            // Resolve an existing command before comparing revisions. A retry after a lost
            // response must recover its original receipt even when newer commands have committed.
            if (_receipts.TryGetValue(receiptKey, out var prior))
            {
                if (!prior.Command.HasSameCanonicalRequest(command))
                    return ValueTask.FromResult(new AggregateAppendResult(
                        AggregateAppendStatus.IdempotencyConflict, null, CurrentRevision(command.Key)));

                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.Replayed,
                    prior.Receipt with { WasReplayed = true },
                    CurrentRevision(command.Key)));
            }

            var currentRevision = CurrentRevision(command.Key);
            if (currentRevision != command.ExpectedRevision)
                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.RevisionConflict, null, currentRevision));

            if (_aggregates.TryGetValue(command.Key, out var existing) &&
                command.Events.Any(item => existing.EventIds.Contains(item.EventId)))
                return ValueTask.FromResult(new AggregateAppendResult(
                    AggregateAppendStatus.DuplicateEventId, null, currentRevision));

            var state = existing ?? new AggregateState();
            var committedRevision = checked(currentRevision + 1);
            var committedEvents = command.Events
                .Select((item, ordinal) => new AggregateEventRecord(item, committedRevision, ordinal))
                .ToArray();

            // Validate the entire batch before publishing any part of it.
            foreach (var item in committedEvents)
            {
                state.Events.Add(item);
                state.EventIds.Add(item.Event.EventId);
            }
            state.Revision = committedRevision;
            if (existing is null) _aggregates.Add(command.Key, state);

            var receipt = new AggregateCommitReceipt(
                command.Key,
                command.IdempotencyKey,
                committedRevision,
                CreateCommitId(command, committedRevision),
                Array.AsReadOnly(committedEvents.Select(item => item.Event.EventId).ToArray()),
                false);
            _receipts.Add(receiptKey, new IdempotencyRecord(command, receipt));

            return ValueTask.FromResult(new AggregateAppendResult(
                AggregateAppendStatus.Committed, receipt, committedRevision));
        }
    }

    private long CurrentRevision(AggregateKey key) =>
        _aggregates.TryGetValue(key, out var state) ? state.Revision : 0;

    private static string CreateCommitId(AggregateAppendCommand command, long revision)
    {
        var identity = string.Join("\n",
            command.Key.Scope,
            command.Key.AggregateType,
            command.Key.AggregateId,
            revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.IdempotencyKey);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
    }
}
