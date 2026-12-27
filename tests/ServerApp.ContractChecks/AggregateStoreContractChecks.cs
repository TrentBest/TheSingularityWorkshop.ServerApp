using ServerApp.Core;

internal static class AggregateStoreContractChecks
{
    public static async Task RunAsync()
    {
        EmptyBatchIsRejected();
        await BatchIsAtomicAndOrdered();
        await StaleRevisionIsRejected();
        await RetryReturnsOriginalReceiptAfterLaterCommit();
        await ChangedRetryIsConflict();
        await HostMetadataIsBoundToIdempotencyFingerprint();
        await EventIdentityIsUniqueWithinAggregate();
        await ConcurrentWritersUseCompareAndSwap();
        await ReadAfterAppendIsConsistent();
        await HistoryPagesAreBoundedOpaqueAndExpiring();
        await AuthorizationPrecedesEveryStoreOperation();
        SnapshotCheckpointEnvelopeIsImmutableAndValidated();
        CanonicalFingerprintBindsCompleteCommand();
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
        var history = await ReadAllHistoryAsync(store, Key());
        Require(result.Status == AggregateAppendStatus.Committed &&
                result.Receipt?.CommittedRevision == 1 &&
                history.Count == 2 &&
                history.All(item => item.AggregateRevision == 1) &&
                history.Select(item => item.Ordinal).SequenceEqual([0, 1]) &&
                history.Select(item => item.Event.EventId).SequenceEqual(["event-a", "event-b"]),
            "The two-event command did not commit atomically at one revision in caller order.");
    }

    private static async Task StaleRevisionIsRejected()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "first", Event("event-a")));
        var stale = await store.AppendAsync(Command(0, "stale", Event("event-b")));
        var history = await ReadAllHistoryAsync(store, Key());
        Require(stale.Status == AggregateAppendStatus.RevisionConflict &&
                stale.Receipt is null && stale.CurrentRevision == 1 && history.Count == 1,
            "A stale compare-and-swap appended events or returned the wrong revision.");
    }

    private static async Task RetryReturnsOriginalReceiptAfterLaterCommit()
    {
        var store = new InMemoryAggregateStore();
        var original = Command(0, "retry-me", Event("event-a"));
        var first = await store.AppendAsync(original);
        await store.AppendAsync(Command(1, "advance", Event("event-b")));
        var retry = await store.AppendAsync(original);

        Require(first.Receipt is not null &&
                retry.Status == AggregateAppendStatus.Replayed &&
                retry.Receipt is { WasReplayed: true } &&
                retry.Receipt.CommitId == first.Receipt.CommitId &&
                retry.Receipt.CommittedRevision == first.Receipt.CommittedRevision &&
                retry.CurrentRevision == 2 &&
                (await ReadAllHistoryAsync(store, Key())).Count == 2,
            "An exact retry did not return its original receipt before checking the now-stale expected revision.");
    }

    private static async Task ChangedRetryIsConflict()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "same-key", Event("event-a", [1])));
        var changed = await store.AppendAsync(Command(0, "same-key", Event("event-a", [2])));
        Require(changed.Status == AggregateAppendStatus.IdempotencyConflict && changed.Receipt is null,
            "Reusing an idempotency key with changed canonical content was accepted.");
    }

    private static async Task HostMetadataIsBoundToIdempotencyFingerprint()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "metadata-key",
            Event("event-a", [1], actorReference: "host:principal-a", correlationId: "correlation-a")));
        var changed = await store.AppendAsync(Command(0, "metadata-key",
            Event("event-a", [1], actorReference: "host:principal-b", correlationId: "correlation-a")));
        Require(changed.Status == AggregateAppendStatus.IdempotencyConflict,
            "A retry silently changed the trusted actor metadata bound to the original command.");
    }

    private static async Task EventIdentityIsUniqueWithinAggregate()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "first", Event("event-a")));
        var duplicate = await store.AppendAsync(Command(1, "second", Event("event-a")));
        Require(duplicate.Status == AggregateAppendStatus.DuplicateEventId &&
                (await ReadAllHistoryAsync(store, Key())).Count == 1,
            "A previously committed event ID was accepted under a different command key.");
    }

    private static async Task ConcurrentWritersUseCompareAndSwap()
    {
        var store = new InMemoryAggregateStore();
        var attempts = Enumerable.Range(0, 24)
            .Select(index => store.AppendAsync(Command(0, $"writer-{index}", Event($"event-{index}"))).AsTask())
            .ToArray();
        var results = await Task.WhenAll(attempts);

        Require(results.Count(item => item.Status == AggregateAppendStatus.Committed) == 1 &&
                results.Count(item => item.Status == AggregateAppendStatus.RevisionConflict) == 23 &&
                (await ReadAllHistoryAsync(store, Key())).Count == 1,
            "Concurrent writers at one expected revision did not produce exactly one commit.");
    }

    private static async Task ReadAfterAppendIsConsistent()
    {
        var store = new InMemoryAggregateStore();
        await store.AppendAsync(Command(0, "read-after-write", Event("event-a")));
        var read = await store.ReadAsync(Key());
        Require(read.Revision == 1 && read.EventCount == 1,
            "A committed append was not visible through the subsequent aggregate read.");
    }

    private static async Task HistoryPagesAreBoundedOpaqueAndExpiring()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var store = new InMemoryAggregateStore(clock);
        await store.AppendAsync(Command(0, "history-batch",
            Event("event-a"), Event("event-b"), Event("event-c"), Event("event-d"), Event("event-e")));

        var first = await store.ReadHistoryPageAsync(Key(), null, 2);
        var firstCursor = first.NextCursor
            ?? throw new InvalidOperationException("The first page did not provide a continuation cursor.");
        var second = await store.ReadHistoryPageAsync(Key(), firstCursor, 2);
        var secondCursor = second.NextCursor
            ?? throw new InvalidOperationException("The second page did not provide a continuation cursor.");
        var third = await store.ReadHistoryPageAsync(Key(), secondCursor, 2);
        var wrongAggregate = await store.ReadHistoryPageAsync(
            new AggregateKey("tenant-a", "world.place", "another-place"), firstCursor, 2);

        Require(first.Status == AggregateHistoryPageStatus.Success &&
                first.Events.Select(item => item.Event.EventId).SequenceEqual(["event-a", "event-b"]) &&
                !string.IsNullOrWhiteSpace(first.NextCursor) &&
                !firstCursor.Contains("world.place", StringComparison.Ordinal) &&
                second.Events.Select(item => item.Event.EventId).SequenceEqual(["event-c", "event-d"]) &&
                third.Events.Select(item => item.Event.EventId).SequenceEqual(["event-e"]) &&
                third.NextCursor is null &&
                wrongAggregate.Status == AggregateHistoryPageStatus.CursorInvalid,
            "History pages were not bounded, ordered, opaque, and bound to their aggregate identity.");

        clock.Advance(TimeSpan.FromMinutes(16));
        var expired = await store.ReadHistoryPageAsync(Key(), firstCursor, 2);
        Require(expired.Status == AggregateHistoryPageStatus.CursorExpired &&
                expired.Events.Count == 0 && expired.NextCursor is null,
            "An expired history cursor did not return an explicit expiry outcome.");
    }

    private static async Task AuthorizationPrecedesEveryStoreOperation()
    {
        var store = new CountingStore();
        var guarded = new AuthorizedAggregateStore(store, new DenyAllPolicy());
        var denied = 0;
        try { await guarded.ReadAsync("principal-a", Key()); }
        catch (UnauthorizedAccessException) { denied++; }
        try { await guarded.ReadHistoryPageAsync("principal-a", Key(), null, 10); }
        catch (UnauthorizedAccessException) { denied++; }
        try { await guarded.AppendAsync("principal-a", Command(0, "unauthorized", Event("event-a"))); }
        catch (UnauthorizedAccessException) { denied++; }

        Require(denied == 3 && store.CallCount == 0,
            "An unauthorized read, history read, or append reached the aggregate store.");
    }

    private static async Task<IReadOnlyList<AggregateEventRecord>> ReadAllHistoryAsync(
        IAggregateStore store,
        AggregateKey key)
    {
        var records = new List<AggregateEventRecord>();
        string? cursor = null;
        do
        {
            var page = await store.ReadHistoryPageAsync(key, cursor, AggregateHistoryPage.MaximumPageSize);
            Require(page.Status == AggregateHistoryPageStatus.Success,
                "A history page could not be read successfully.");
            records.AddRange(page.Events);
            cursor = page.NextCursor;
        } while (cursor is not null);
        return records.AsReadOnly();
    }

    private static AggregateKey Key() => new("tenant-a", "world.place", "place-1");

    private static AggregateAppendCommand Command(
        long revision, string idempotencyKey, params AggregateEventDraft[] events) =>
        new(Key(), revision, idempotencyKey, events);

    private static AggregateEventDraft Event(
        string id,
        byte[]? payload = null,
        string actorReference = "host:principal-a",
        string? correlationId = "correlation-a") =>
        new(id, "place.updated", "city.place.v1", 1, DateTimeOffset.UnixEpoch,
            actorReference, correlationId, null, [], payload ?? System.Text.Encoding.UTF8.GetBytes(id));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class DenyAllPolicy : IAggregateAuthorizationPolicy
    {
        public ValueTask<bool> IsAuthorizedAsync(
            string principal, AggregateKey key, AggregateAccessOperation operation,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(false);
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialTime) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialTime;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan amount) => _utcNow += amount;
    }

    private sealed class CountingStore : IAggregateStore
    {
        public int CallCount { get; private set; }
        public ValueTask<AggregateReadResult> ReadAsync(AggregateKey key, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(new AggregateReadResult(0, 0));
        }
        public ValueTask<AggregateHistoryPage> ReadHistoryPageAsync(AggregateKey key, string? cursor, int pageSize, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(new AggregateHistoryPage(
                AggregateHistoryPageStatus.Success, 0, 1,
                Array.Empty<AggregateEventRecord>(), null));
        }
        public ValueTask<AggregateAppendResult> AppendAsync(AggregateAppendCommand command, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return ValueTask.FromResult(new AggregateAppendResult(AggregateAppendStatus.Committed, null, 0));
        }
    }

    private static void SnapshotCheckpointEnvelopeIsImmutableAndValidated()
    {
        var key = Key();
        var payload = System.Text.Encoding.UTF8.GetBytes("domain-owned opaque snapshot");
        var checkpoint = AggregateSnapshotCheckpoint.Create(key, 3, "city.place.snapshot", 1, payload);
        payload[0] = 0;

        Require(System.Text.Encoding.UTF8.GetString(checkpoint.CanonicalPayload.Span) ==
                "domain-owned opaque snapshot",
            "The checkpoint retained a caller-mutable payload buffer.");

        var returnedPayload = checkpoint.CanonicalPayload.ToArray();
        returnedPayload[0] = 0;
        Require(System.Text.Encoding.UTF8.GetString(checkpoint.CanonicalPayload.Span) ==
                "domain-owned opaque snapshot",
            "A payload copy exposed mutable checkpoint storage.");

        checkpoint.ValidateFor(key, 3);
        checkpoint.ValidateFor(key, 4);
        AssertThrows<InvalidDataException>(
            () => checkpoint.ValidateFor(new AggregateKey("tenant-a", "world.place", "other"), 3),
            "A checkpoint for a different aggregate was accepted.");
        AssertThrows<InvalidDataException>(
            () => checkpoint.ValidateFor(key, 2),
            "A checkpoint ahead of the committed aggregate revision was accepted.");

        var invalidDigest = checkpoint.Checksum.ToArray();
        invalidDigest[0] ^= 0xFF;
        var corrupted = new AggregateSnapshotCheckpoint(
            key, 3, checkpoint.SchemaId, checkpoint.SchemaVersion,
            checkpoint.CanonicalPayload.Span, invalidDigest);
        AssertThrows<InvalidDataException>(
            () => corrupted.ValidateFor(key, 3),
            "A checkpoint with a mismatched checksum was accepted.");
    }

    private static void AssertThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }


    private static void CanonicalFingerprintBindsCompleteCommand()
    {
        var original = Command(0, "fingerprint-key",
            Event("event-a", [1, 2], actorReference: "host:principal-a", correlationId: "correlation-a"),
            Event("event-b", [3, 4]));
        var exactRetry = Command(0, "fingerprint-key",
            Event("event-a", [1, 2], actorReference: "host:principal-a", correlationId: "correlation-a"),
            Event("event-b", [3, 4]));
        var changedActor = Command(0, "fingerprint-key",
            Event("event-a", [1, 2], actorReference: "host:principal-b", correlationId: "correlation-a"),
            Event("event-b", [3, 4]));
        var changedPayload = Command(0, "fingerprint-key",
            Event("event-a", [1, 9], actorReference: "host:principal-a", correlationId: "correlation-a"),
            Event("event-b", [3, 4]));
        var reordered = Command(0, "fingerprint-key",
            Event("event-b", [3, 4]),
            Event("event-a", [1, 2], actorReference: "host:principal-a", correlationId: "correlation-a"));

        var immutablePayloadEvent = Event("immutable-payload", [8, 9]);
        var immutablePayloadCommand = Command(0, "immutable-payload-key", immutablePayloadEvent);
        var beforePayloadExposure = immutablePayloadCommand.ComputeCanonicalFingerprint();
        var exposedMemory = immutablePayloadEvent.CanonicalPayload;
        if (!System.Runtime.InteropServices.MemoryMarshal.TryGetArray(exposedMemory, out var exposedSegment) ||
            exposedSegment.Array is null)
            throw new InvalidOperationException("The payload memory could not be inspected by the immutability contract.");
        exposedSegment.Array[exposedSegment.Offset] ^= 0xFF;
        Require(beforePayloadExposure.SequenceEqual(immutablePayloadCommand.ComputeCanonicalFingerprint()),
            "A read-only payload memory view exposed mutable command storage.");

        var expected = original.ComputeCanonicalFingerprint();
        Require(expected.Length == 32 &&
                expected.SequenceEqual(exactRetry.ComputeCanonicalFingerprint()) &&
                !expected.SequenceEqual(changedActor.ComputeCanonicalFingerprint()) &&
                !expected.SequenceEqual(changedPayload.ComputeCanonicalFingerprint()) &&
                !expected.SequenceEqual(reordered.ComputeCanonicalFingerprint()),
            "The canonical fingerprint did not deterministically bind the complete ordered command and host metadata.");
    }

}
