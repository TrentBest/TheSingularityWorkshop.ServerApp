using ServerApp.Core;

internal static class AggregateStoreContractChecks
{
    public static async Task RunAsync()
    {
        EmptyBatchIsRejected();
        await AppendIsAtomicAndOrdered();
        await ExactRetryWinsBeforeRevisionCheck();
        await ChangedRetryConflicts();
        await DuplicateEventIdsAreRejectedWithoutPartialAppend();
        await ConcurrentWritersUseCompareAndSwap();
        await HostAuthorizationPrecedesStoreAccess();
    }

    private static void EmptyBatchIsRejected()
    {
        try
        {
            _ = Command(Key("empty"), "empty", 0);
            throw new InvalidOperationException("An empty batch was accepted.");
        }
        catch (ArgumentException) { }
    }

    private static async Task AppendIsAtomicAndOrdered()
    {
        var store = new InMemoryAggregateEventStore();
        var key = Key("atomic");
        var result = await store.AppendAsync(Command(key, "batch-1", 0,
            Event("event-a", [1, 2]), Event("event-b", [3, 4])));
        var events = await store.ReadAsync(key);

        Require(result.Status == AggregateAppendStatus.Committed &&
                result.Receipt?.CommittedRevision == 1 &&
                result.Receipt.EventIds.SequenceEqual(["event-a", "event-b"]),
            "The two-event command did not produce one revision and an ordered receipt.");
        Require(events.Count == 2 &&
                events.Select(item => (item.Revision, item.Ordinal, item.EventId))
                    .SequenceEqual([(1L, 0, "event-a"), (1L, 1, "event-b")]) &&
                events[0].CanonicalPayload.Span.SequenceEqual(new byte[] { 1, 2 }),
            "The committed batch was not visible atomically in ordinal order with its original payload.");
    }

    private static async Task ExactRetryWinsBeforeRevisionCheck()
    {
        var store = new InMemoryAggregateEventStore();
        var key = Key("retry");
        var original = Command(key, "command-a", 0, Event("retry-a", [10]));
        var first = await store.AppendAsync(original);
        var later = await store.AppendAsync(Command(key, "command-b", 1, Event("later-b", [20])));
        var retry = await store.AppendAsync(original);

        Require(first.Status == AggregateAppendStatus.Committed &&
                later.Status == AggregateAppendStatus.Committed &&
                retry.Status == AggregateAppendStatus.Committed &&
                retry.Receipt is { WasReplay: true, CommittedRevision: 1 } &&
                retry.Receipt.CommitIdentity == first.Receipt!.CommitIdentity &&
                retry.CurrentRevision == 2 &&
                (await store.ReadAsync(key)).Count == 2,
            "An exact retry after a later commit did not return its original receipt without appending again.");
    }

    private static async Task ChangedRetryConflicts()
    {
        var store = new InMemoryAggregateEventStore();
        var key = Key("conflict");
        await store.AppendAsync(Command(key, "same-key", 0, Event("event-a", [1])));
        var changed = await store.AppendAsync(Command(key, "same-key", 0, Event("event-a", [9])));
        Require(changed.Status == AggregateAppendStatus.IdempotencyConflict &&
                changed.Receipt is null &&
                (await store.ReadAsync(key)).Count == 1,
            "Reusing an idempotency key with changed canonical content was not rejected.");
    }

    private static async Task DuplicateEventIdsAreRejectedWithoutPartialAppend()
    {
        var store = new InMemoryAggregateEventStore();
        var key = Key("event-ids");
        await store.AppendAsync(Command(key, "first", 0, Event("already-used", [1])));
        var duplicateBatch = await store.AppendAsync(Command(key, "second", 1,
            Event("new-but-must-not-commit", [2]), Event("already-used", [3])));
        var events = await store.ReadAsync(key);

        Require(duplicateBatch.Status == AggregateAppendStatus.DuplicateEventId &&
                duplicateBatch.CurrentRevision == 1 &&
                events.Count == 1 && events[0].EventId == "already-used",
            "A duplicate ID in a batch partially appended its otherwise-new event.");
    }

    private static async Task ConcurrentWritersUseCompareAndSwap()
    {
        var store = new InMemoryAggregateEventStore();
        var key = Key("concurrency");
        var attempts = Enumerable.Range(0, 24)
            .Select(index => store.AppendAsync(Command(
                key, $"writer-{index}", 0, Event($"event-{index}", [(byte)index]))).AsTask())
            .ToArray();
        var results = await Task.WhenAll(attempts);

        Require(results.Count(result => result.Status == AggregateAppendStatus.Committed) == 1 &&
                results.Count(result => result.Status == AggregateAppendStatus.RevisionConflict) == 23 &&
                (await store.ReadAsync(key)).Count == 1,
            "Concurrent writers did not produce exactly one winner at expected revision zero.");
    }

    private static async Task HostAuthorizationPrecedesStoreAccess()
    {
        var inner = new InMemoryAggregateEventStore();
        var counting = new CountingStore(inner);
        var authorizer = new DenyAllAuthorizer();
        var hostBoundary = new AuthorizedAggregateEventStore(counting, authorizer);
        var key = Key("authorization");
        var denied = false;
        try
        {
            await hostBoundary.AppendAsync("visitor-unauthorized",
                Command(key, "denied", 0, Event("must-not-exist", [1])));
        }
        catch (UnauthorizedAccessException) { denied = true; }

        Require(denied && authorizer.DecisionCount == 1 &&
                counting.AppendCount == 0 &&
                (await inner.ReadAsync(key)).Count == 0,
            "An unauthorized host command reached the underlying aggregate store.");
    }

    private static AggregateKey Key(string id) => new("test-tenant", "test.aggregate", id);

    private static AggregateAppendCommand Command(
        AggregateKey key, string idempotencyKey, long revision, params AggregateEventDraft[] events) =>
        new(key, idempotencyKey, revision, events);

    private static AggregateEventDraft Event(string id, byte[] payload) => new(
        id, "test.changed", "test.schema", 1, DateTimeOffset.UnixEpoch,
        "host:visitor-1", "correlation-1", null,
        new Dictionary<string, long> { ["source-world"] = 4 }, payload);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class DenyAllAuthorizer : IAggregateStoreAuthorizer
    {
        public int DecisionCount { get; private set; }
        public ValueTask<bool> IsAuthorizedAsync(
            string principalReference, AggregateKey key, AggregateStoreOperation operation,
            CancellationToken cancellationToken = default)
        {
            DecisionCount++;
            return ValueTask.FromResult(false);
        }
    }

    private sealed class CountingStore(IAggregateEventStore inner) : IAggregateEventStore
    {
        public int AppendCount { get; private set; }
        public ValueTask<AggregateAppendResult> AppendAsync(
            AggregateAppendCommand command, CancellationToken cancellationToken = default)
        {
            AppendCount++;
            return inner.AppendAsync(command, cancellationToken);
        }
        public ValueTask<IReadOnlyList<AggregateEventEnvelope>> ReadAsync(
            AggregateKey key, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(key, cancellationToken);
    }
}
