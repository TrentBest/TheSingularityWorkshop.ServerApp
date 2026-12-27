using System.Security.Cryptography;
using System.Text;
using ServerApp.Core;

/// <summary>Deterministic test-only adapter and executable checks for the aggregate-store contract.</summary>
internal static class AggregateStoreContractChecks
{
    public static async Task RunAsync()
    {
        EmptyBatchIsRejected();
        await BatchIsAtomicAndOrdered();
        await StaleRevisionIsRejected();
        await RetryReturnsOriginalReceiptAfterLaterCommit();
        await ChangedRetryIsConflict();
        await EventIdentityIsUniqueWithinAggregate();
        await ConcurrentWritersUseCompareAndSwap();
        await ReadAfterAppendIsConsistent();
        await AuthorizationPrecedesEveryStoreOperation();
    }

    private static void EmptyBatchIsRejected()
    {
        try
        {
            _ = new AggregateAppendCommand(Key(), 0, "empty", []);
            throw new InvalidOperationException("An empty batch was accepted.");
        }
        catch (ArgumentException) { }
    }

    private static async Task BatchIsAtomicAndOrdered()
    {
        var store = new InMemoryAggregateStore();
        var result = await store.AppendAsync(Command(0, "batch-1", Event("event-a"), Event("event-b")));
        var history = await store.ReadHistoryAsync(Key());
        Assert(result.Status == AggregateAppendStatus.Committed && result.Receipt?.CommittedRevision == 1,
            "A multi-event command did not commit exactly one aggregate revision.");
        Assert(history.Count == 2 && history.All(x => x.AggregateRevision == 1) &&
               history.Select(x => x.Ordinal).SequenceEqual([0, 1]) &&
               history.Select(x => x.Event.EventId).SequenceEqual(["event-a", "event-b"]),
            "The batch was not visible atomically with one revision and stable caller order.");
    }

    private static async Task StaleRevisionIsRejected()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "first", Event("event-a")));
        var stale = await store.AppendAsync(Command(0, "stale", Event("event-b")));
        var history = await store.ReadHistoryAsync(Key());
        Assert(stale.Status == AggregateAppendStatus.RevisionConflict && stale.Receipt is null &&
               stale.CurrentRevision == 1 && history.Count == 1,
            "A stale compare-and-swap appended events or returned the wrong revision.");
    }

    private static async Task RetryReturnsOriginalReceiptAfterLaterCommit()
    {
        var store = new InMemoryAggregateStore();
        var original = Command(0, "retry-me", Event("event-a"));
        var first = await store.AppendAsync(original);
        await store.AppendAsync(Command(1, "advance", Event("event-b")));
        var retry = await store.AppendAsync(original);
        Assert(first.Receipt is not null && retry.Status == AggregateAppendStatus.Replayed &&
               retry.Receipt is { WasReplayed: true } &&
               retry.Receipt.CommitId == first.Receipt.CommitId &&
               retry.Receipt.CommittedRevision == first.Receipt.CommittedRevision &&
               (await store.ReadHistoryAsync(Key())).Count == 2,
            "An exact retry did not return its original receipt before checking the now-stale expected revision.");
    }

    private static async Task ChangedRetryIsConflict()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "same-key", Event("event-a", payload: [1])));
        var changed = await store.AppendAsync(Command(0, "same-key", Event("event-a", payload: [2])));
        Assert(changed.Status == AggregateAppendStatus.IdempotencyConflict && changed.Receipt is null,
            "Reusing an idempotency key with changed canonical content was accepted.");
    }

    private static async Task EventIdentityIsUniqueWithinAggregate()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "first", Event("event-a")));
        var duplicate = await store.AppendAsync(Command(1, "second", Event("event-a")));
        Assert(duplicate.Status == AggregateAppendStatus.DuplicateEventId &&
               (await store.ReadHistoryAsync(Key())).Count == 1,
            "A previously committed event ID was accepted under a different command key.");
    }

    private static async Task ConcurrentWritersUseCompareAndSwap()
    {
        var store = new InMemoryAggregateStore();
        var results = await Task.WhenAll(
            store.AppendAsync(Command(0, "writer-a", Event("event-a"))).AsTask(),
            store.AppendAsync(Command(0, "writer-b", Event("event-b"))).AsTask());
        Assert(results.Count(x => x.Status == AggregateAppendStatus.Committed) == 1 &&
               results.Count(x => x.Status == AggregateAppendStatus.RevisionConflict) == 1 &&
               (await store.ReadHistoryAsync(Key())).Count == 1,
            "Concurrent writers at one expected revision did not produce exactly one commit.");
    }

    private static async Task ReadAfterAppendIsConsistent()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "read-after-write", Event("event-a")));
        var read = await store.ReadAsync(Key());
        Assert(read.Revision == 1 && read.Events.Count == 1 && read.Events[0].Event.EventId == "event-a",
            "A committed append was not visible through the subsequent aggregate read.");
    }

    private static async Task AuthorizationPrecedesEveryStoreOperation()
    {
        var store = new CountingStore();
        var guarded = new AuthorizedAggregateStore(store, new DenyAllPolicy());
        var denied = 0;
        try { await guarded.ReadAsync("principal-a", Key()); }
        catch (UnauthorizedAccessException) { denied++; }
        try { await guarded.ReadHistoryAsync("principal-a", Key()); }
        catch (UnauthorizedAccessException) { denied++; }
        try { await guarded.AppendAsync("principal-a", Command(0, "unauthorized", Event("event-a"))); }
        catch (UnauthorizedAccessException) { denied++; }
        Assert(denied == 3 && store.CallCount == 0,
            "An unauthorized operation reached the aggregate store.");
    }

    private static AggregateKey Key() => new("tenant-a", "world.place", "place-1");

    private static AggregateAppendCommand Command(long revision, string idempotencyKey, params AggregateEventDraft[] events) =>
        new(Key(), revision, idempotencyKey, events);

    private static AggregateEventDraft Event(string id, byte[]? payload = null) =>
        new(id, "place.updated", "city.place.v1", 1, DateTimeOffset.UnixEpoch,
            "host:principal-a", "correlation-a", null, [], payload ?? Encoding.UTF8.GetBytes(id));

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class InMemoryAggregateStore : IAggregateStore
    {
        private sealed class AggregateState
        {
            public long Revision;
            public readonly List<AggregateEventRecord> Events = [];
            public readonly HashSet<string> EventIds = new(StringComparer.Ordinal);
        }

        private readonly object _gate = new();
        private readonly Dictionary<AggregateKey, AggregateState> _aggregates = [];
        private readonly Dictionary<(AggregateKey Key, string IdempotencyKey), (AggregateAppendCommand Command, AggregateCommitReceipt Receipt)> _receipts = [];

        public ValueTask<AggregateReadResult> ReadAsync(AggregateKey key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (!_aggregates.TryGetValue(key, out var state))
                    return ValueTask.FromResult(new AggregateReadResult(0, Array.Empty<AggregateEventRecord>()));
                return ValueTask.FromResult(new AggregateReadResult(state.Revision, Array.AsReadOnly(state.Events.ToArray())));
            }
        }

        public ValueTask<IReadOnlyList<AggregateEventRecord>> ReadHistoryAsync(AggregateKey key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                IReadOnlyList<AggregateEventRecord> history = _aggregates.TryGetValue(key, out var state)
                    ? Array.AsReadOnly(state.Events.ToArray())
                    : Array.Empty<AggregateEventRecord>();
                return ValueTask.FromResult(history);
            }
        }

        public ValueTask<AggregateAppendResult> AppendAsync(AggregateAppendCommand command, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                var receiptKey = (command.Key, command.IdempotencyKey);
                if (_receipts.TryGetValue(receiptKey, out var prior))
                {
                    if (!prior.Command.CanonicallyEquals(command))
                        return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.IdempotencyConflict, null, CurrentRevision(command.Key)));
                    return ValueTask.FromResult(new AggregateAppendResult(
                        AggregateAppendStatus.Replayed, prior.Receipt with { WasReplayed = true }, CurrentRevision(command.Key)));
                }

                var current = CurrentRevision(command.Key);
                if (current != command.ExpectedRevision)
                    return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.RevisionConflict, null, current));

                var state = GetOrCreate(command.Key);
                if (command.Events.Any(x => state.EventIds.Contains(x.EventId)))
                    return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.DuplicateEventId, null, current));

                var revision = current + 1;
                for (var ordinal = 0; ordinal < command.Events.Count; ordinal++)
                {
                    var item = command.Events[ordinal];
                    state.Events.Add(new AggregateEventRecord(item, revision, ordinal));
                    state.EventIds.Add(item.EventId);
                }

                state.Revision = revision;
                var commitId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                    command.Key.Scope + "\n" + command.Key.AggregateType + "\n" + command.Key.AggregateId + "\n" + command.IdempotencyKey)));
                var receipt = new AggregateCommitReceipt(command.Key, command.IdempotencyKey, revision,
                    commitId, Array.AsReadOnly(command.Events.Select(x => x.EventId).ToArray()), false);
                _receipts.Add(receiptKey, (command, receipt));
                return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.Committed, receipt, revision));
            }
        }

        private long CurrentRevision(AggregateKey key) => _aggregates.TryGetValue(key, out var state) ? state.Revision : 0;
        private AggregateState GetOrCreate(AggregateKey key)
        {
            if (!_aggregates.TryGetValue(key, out var state))
                _aggregates.Add(key, state = new AggregateState());
            return state;
        }
    }

    private sealed class DenyAllPolicy : IAggregateAuthorizationPolicy
    {
        public ValueTask<bool> IsAuthorizedAsync(string principal, AggregateKey key, AggregateAccessOperation operation, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(false);
    }

    private sealed class CountingStore : IAggregateStore
    {
        public int CallCount { get; private set; }
        public ValueTask<AggregateReadResult> ReadAsync(AggregateKey key, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(new AggregateReadResult(0, Array.Empty<AggregateEventRecord>()));
        }
        public ValueTask<IReadOnlyList<AggregateEventRecord>> ReadHistoryAsync(AggregateKey key, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult<IReadOnlyList<AggregateEventRecord>>(Array.Empty<AggregateEventRecord>());
        }
        public ValueTask<AggregateAppendResult> AppendAsync(AggregateAppendCommand command, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.Committed, null, 0));
        }
    }
}
