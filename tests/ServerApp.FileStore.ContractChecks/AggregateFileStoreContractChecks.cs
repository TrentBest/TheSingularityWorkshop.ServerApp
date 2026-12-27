using ServerApp.Core;
using ServerApp.FileStore;
using System.Diagnostics;

internal static class AggregateFileStoreContractChecks
{
    public static async Task RunAsync()
    {
        await ReopensDurableBatchesAndReceipts();
        await HistoryPagesAreBoundedOpaqueAndExpire();
        await RecoversTornTailAndContinues();
        await RejectsCompleteChecksumCorruption();
        await RejectsUnknownJournalSchema();
        await ArbitratesConcurrentStoreInstances();
        await ArbitratesSeparateProcesses();
        await LockWaitIsBounded();
        await DuplicateEventIdBatchDoesNotPartiallyCommit();
        await OpensAndAppendsManifestedJournalGeneration();
        await RestoresCheckpointIndexesBeforeJournalReplay();
        await CompactsAndPreservesRetryAndSuffixSemantics();
        await CompactionPreservesUncheckpointedAggregateHistories();
        await ResolvesOutcomeUnknownCompactionRetryWithoutAnotherGeneration();
        await GenerationInstallFaultsSelectOnlyOldOrNewState();
    }

    private static async Task ReopensDurableBatchesAndReceipts()
    {
        using var directory = new TemporaryDirectory();
        var key = Key();
        var firstStore = new FileAggregateStore(directory.Path);
        var original = Command(key, 0, "command-a", Event("event-a"), Event("event-b"));
        var first = await firstStore.AppendAsync(original);
        var later = await firstStore.AppendAsync(Command(key, 1, "command-b", Event("event-c")));

        var reopened = new FileAggregateStore(directory.Path);
        var retry = await reopened.AppendAsync(original);
        var read = await reopened.ReadAsync(key);
        var history = await ReadAllHistoryAsync(reopened, key);

        Require(first.Status == AggregateAppendStatus.Committed &&
                later.Status == AggregateAppendStatus.Committed &&
                retry.Status == AggregateAppendStatus.Replayed &&
                retry.Receipt is { WasReplayed: true, CommittedRevision: 1 } &&
                retry.Receipt.CommitId == first.Receipt!.CommitId &&
                retry.CurrentRevision == 2,
            "A restarted file store did not recover the original receipt before evaluating the stale expected revision.");
        Require(read.Revision == 2 && read.EventCount == 3 &&
                history.Select(item => (item.AggregateRevision, item.Ordinal, item.Event.EventId))
                    .SequenceEqual([
                        (1L, 0, "event-a"),
                        (1L, 1, "event-b"),
                        (2L, 0, "event-c")
                    ]),
            "The journal did not reconstruct ordered batches and revisions after restart.");
    }

    private static async Task HistoryPagesAreBoundedOpaqueAndExpire()
    {
        using var directory = new TemporaryDirectory();
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var firstStore = new FileAggregateStore(directory.Path, timeProvider: clock);
        await firstStore.AppendAsync(Command(Key(), 0, "history-page",
            Event("event-a"), Event("event-b"), Event("event-c"), Event("event-d"), Event("event-e")));

        var first = await firstStore.ReadHistoryPageAsync(Key(), null, 2);
        var firstCursor = first.NextCursor
            ?? throw new InvalidOperationException("The first history page did not return a continuation cursor.");
        var reopenedStore = new FileAggregateStore(directory.Path, timeProvider: clock);
        var second = await reopenedStore.ReadHistoryPageAsync(Key(), firstCursor, 2);
        var secondCursor = second.NextCursor
            ?? throw new InvalidOperationException("The second history page did not return a continuation cursor.");
        var third = await reopenedStore.ReadHistoryPageAsync(Key(), secondCursor, 2);
        var wrongAggregate = await reopenedStore.ReadHistoryPageAsync(
            new AggregateKey("tenant-file", "test.aggregate", "other-world"), firstCursor, 2);
        var cursorParts = firstCursor.Split('.');
        var changedSignature = (cursorParts[1][0] == 'A' ? "B" : "A") + cursorParts[1][1..];
        var tampered = await reopenedStore.ReadHistoryPageAsync(
            Key(), cursorParts[0] + "." + changedSignature, 2);

        Require(first.Status == AggregateHistoryPageStatus.Success &&
                first.Events.Select(item => item.Event.EventId).SequenceEqual(["event-a", "event-b"]) &&
                !firstCursor.Contains("world-1", StringComparison.Ordinal) &&
                second.Events.Select(item => item.Event.EventId).SequenceEqual(["event-c", "event-d"]) &&
                third.Events.Select(item => item.Event.EventId).SequenceEqual(["event-e"]) &&
                third.NextCursor is null &&
                wrongAggregate.Status == AggregateHistoryPageStatus.CursorInvalid &&
                tampered.Status == AggregateHistoryPageStatus.CursorInvalid,
            "File-store history cursors did not provide bounded, ordered, aggregate-bound pages.");

        clock.Advance(TimeSpan.FromMinutes(16));
        var expired = await reopenedStore.ReadHistoryPageAsync(Key(), firstCursor, 2);
        Require(expired.Status == AggregateHistoryPageStatus.CursorExpired &&
                expired.Events.Count == 0 && expired.NextCursor is null,
            "An expired file-store cursor did not return an explicit expiry result.");
    }

    private static async Task RecoversTornTailAndContinues()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        await store.AppendAsync(Command(Key(), 0, "first", Event("event-a")));
        var journalPath = Path.Combine(directory.Path, "aggregate-events.journal");
        var validLength = new FileInfo(journalPath).Length;
        await using (var tail = new FileStream(journalPath, FileMode.Append, FileAccess.Write, FileShare.Read))
            await tail.WriteAsync(new byte[] { 0x53, 0x57, 0x41, 0x47, 0x4A });

        var reopened = new FileAggregateStore(directory.Path);
        var recovered = await reopened.ReadAsync(Key());
        Require(recovered.Revision == 1 && new FileInfo(journalPath).Length == validLength,
            "Recovery did not truncate only the incomplete final journal header.");
        var next = await reopened.AppendAsync(Command(Key(), 1, "second", Event("event-b")));
        Require(next.Status == AggregateAppendStatus.Committed &&
                (await ReadAllHistoryAsync(reopened, Key())).Count == 2,
            "The journal could not continue after repairing its torn tail.");
    }

    private static async Task RejectsCompleteChecksumCorruption()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        await store.AppendAsync(Command(Key(), 0, "first", Event("event-a")));
        var journalPath = Path.Combine(directory.Path, "aggregate-events.journal");
        var bytes = await File.ReadAllBytesAsync(journalPath);
        bytes[^1] ^= 0x5A;
        await File.WriteAllBytesAsync(journalPath, bytes);

        await AssertThrows<InvalidDataException>(
            () => new FileAggregateStore(directory.Path).ReadAsync(Key()).AsTask(),
            "A complete journal frame with an invalid checksum was accepted.");
    }

    private static async Task RejectsUnknownJournalSchema()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        await store.AppendAsync(Command(Key(), 0, "first", Event("event-a")));
        var journalPath = Path.Combine(directory.Path, "aggregate-events.journal");
        var bytes = await File.ReadAllBytesAsync(journalPath);
        bytes[8] = 99;
        await File.WriteAllBytesAsync(journalPath, bytes);

        await AssertThrows<NotSupportedException>(
            () => new FileAggregateStore(directory.Path).ReadAsync(Key()).AsTask(),
            "An unknown aggregate journal schema was accepted.");
    }

    private static async Task ArbitratesConcurrentStoreInstances()
    {
        using var directory = new TemporaryDirectory();
        var first = new FileAggregateStore(directory.Path);
        var second = new FileAggregateStore(directory.Path);
        var outcomes = await Task.WhenAll(
            first.AppendAsync(Command(Key(), 0, "writer-a", Event("event-a"))).AsTask(),
            second.AppendAsync(Command(Key(), 0, "writer-b", Event("event-b"))).AsTask());

        Require(outcomes.Count(item => item.Status == AggregateAppendStatus.Committed) == 1 &&
                outcomes.Count(item => item.Status == AggregateAppendStatus.RevisionConflict) == 1 &&
                (await first.ReadAsync(Key())).EventCount == 1,
            "Separate store instances committed the same expected aggregate revision.");
    }

    private static async Task ArbitratesSeparateProcesses()
    {
        using var directory = new TemporaryDirectory();
        using var first = StartWriter(directory.Path, "process-a", "event-a");
        using var second = StartWriter(directory.Path, "process-b", "event-b");
        await Task.WhenAll(first.WaitForExitAsync(), second.WaitForExitAsync());
        var exitCodes = new[] { first.ExitCode, second.ExitCode }.Order().ToArray();
        var history = await ReadAllHistoryAsync(new FileAggregateStore(directory.Path), Key());

        Require(exitCodes.SequenceEqual([0, 23]) && history.Count == 1,
            "Independent processes did not serialize writers through the exclusive journal lock.");
    }

    private static async Task LockWaitIsBounded()
    {
        using var directory = new TemporaryDirectory();
        var lockPath = Path.Combine(directory.Path, "aggregate-events.lock");
        using var heldLock = new FileStream(
            lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var store = new FileAggregateStore(directory.Path, TimeSpan.FromMilliseconds(100));
        var timedOut = false;
        try { await store.ReadAsync(Key()); }
        catch (TimeoutException) { timedOut = true; }

        Require(timedOut, "The aggregate store waited indefinitely for an unavailable journal lock.");
    }

    public static async Task<int> RunWriterProcessAsync(
        string directoryPath,
        string idempotencyKey,
        string eventId)
    {
        var result = await new FileAggregateStore(directoryPath).AppendAsync(
            Command(Key(), 0, idempotencyKey, Event(eventId)));
        Console.WriteLine($"AGGREGATE_WRITER_STATUS={result.Status}");
        return result.Status switch
        {
            AggregateAppendStatus.Committed => 0,
            AggregateAppendStatus.RevisionConflict => 23,
            _ => 1
        };
    }

    private static Process StartWriter(string directoryPath, string idempotencyKey, string eventId)
    {
        var assemblyPath = typeof(AggregateFileStoreContractChecks).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(assemblyPath);
        start.ArgumentList.Add("--aggregate-writer");
        start.ArgumentList.Add(directoryPath);
        start.ArgumentList.Add(idempotencyKey);
        start.ArgumentList.Add(eventId);
        return Process.Start(start)
            ?? throw new InvalidOperationException("Could not start aggregate writer child process.");
    }

    private static async Task DuplicateEventIdBatchDoesNotPartiallyCommit()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        await store.AppendAsync(Command(Key(), 0, "first", Event("event-a")));
        var rejected = await store.AppendAsync(Command(Key(), 1, "duplicate-batch",
            Event("event-b"), Event("event-a")));
        var history = await ReadAllHistoryAsync(store, Key());

        Require(rejected.Status == AggregateAppendStatus.DuplicateEventId &&
                rejected.CurrentRevision == 1 &&
                history.Count == 1 && history[0].Event.EventId == "event-a",
            "A duplicate event ID caused part of a multi-event file-store command to commit.");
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
                "A bounded history page could not be read.");
            records.AddRange(page.Events);
            cursor = page.NextCursor;
        } while (cursor is not null);
        return records.AsReadOnly();
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialTime) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialTime;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan amount) => _utcNow += amount;
    }

    private static AggregateKey Key() => new("tenant-file", "test.aggregate", "world-1");

    private static AggregateAppendCommand Command(
        AggregateKey key,
        long revision,
        string idempotencyKey,
        params AggregateEventDraft[] events) =>
        new(key, revision, idempotencyKey, events);

    private static AggregateEventDraft Event(string id) => new(
        id,
        "test.changed",
        "test.schema",
        1,
        DateTimeOffset.UnixEpoch,
        "host:visitor-1",
        "correlation-file-store",
        null,
        [new AggregateDependencyRevision("source-world", 7)],
        System.Text.Encoding.UTF8.GetBytes(id));

    private static async Task AssertThrows<TException>(Func<Task> action, string message)
        where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task OpensAndAppendsManifestedJournalGeneration()
    {
        using var directory = new TemporaryDirectory();
        var identity = Guid.NewGuid();
        var manifest = new AggregateGenerationManifest(
            3, 7, identity,
            $"aggregate-events-g{3:D20}-{identity:N}.journal",
            null, null, null, null, null);
        var journalPath = Path.Combine(directory.Path, manifest.JournalFileName);
        await File.WriteAllBytesAsync(journalPath, AggregateGenerationJournalHeaderCodec.Create(manifest));
        await File.WriteAllBytesAsync(
            Path.Combine(directory.Path, AggregateGenerationManifestCodec.ManifestFileName),
            AggregateGenerationManifestCodec.Encode(manifest));

        var store = new FileAggregateStore(directory.Path);
        var initialPage = await store.ReadHistoryPageAsync(Key(), null, 10);
        var committed = await store.AppendAsync(Command(Key(), 0, "generation-command", Event("generation-event")));
        var reopened = new FileAggregateStore(directory.Path);
        var head = await reopened.ReadAsync(Key());
        var history = await ReadAllHistoryAsync(reopened, Key());

        Require(initialPage.Status == AggregateHistoryPageStatus.Success &&
                initialPage.RetentionEpoch == 7 &&
                committed.Status == AggregateAppendStatus.Committed &&
                head.Revision == 1 && head.EventCount == 1 &&
                history.Count == 1 &&
                history[0].AggregateRevision == 1 &&
                history[0].Event.EventId == "generation-event" &&
                new FileInfo(journalPath).Length > AggregateGenerationJournalHeaderCodec.HeaderLength,
            "FileAggregateStore did not recover, append, and reopen a manifest-bound journal generation.");

        using var checkpointDirectory = new TemporaryDirectory();
        var checkpointIdentity = Guid.NewGuid();
        var checkpointJournalName = $"aggregate-events-g{1:D20}-{checkpointIdentity:N}.journal";
        var checkpointName = $"aggregate-checkpoint-g{1:D20}-{checkpointIdentity:N}.bin";
        var checkpointBytes = System.Text.Encoding.UTF8.GetBytes("opaque checkpoint");
        var checkpointManifest = new AggregateGenerationManifest(
            1, 2, checkpointIdentity, checkpointJournalName,
            checkpointName, "domain.snapshot.v1", 1, 1,
            System.Security.Cryptography.SHA256.HashData(checkpointBytes));
        await File.WriteAllBytesAsync(
            Path.Combine(checkpointDirectory.Path, checkpointJournalName),
            AggregateGenerationJournalHeaderCodec.Create(checkpointManifest));
        await File.WriteAllBytesAsync(Path.Combine(checkpointDirectory.Path, checkpointName), checkpointBytes);
        await File.WriteAllBytesAsync(
            Path.Combine(checkpointDirectory.Path, AggregateGenerationManifestCodec.ManifestFileName),
            AggregateGenerationManifestCodec.Encode(checkpointManifest));

        await AssertThrows<NotSupportedException>(
            () => new FileAggregateStore(checkpointDirectory.Path).ReadAsync(Key()).AsTask(),
            "A checkpoint-bearing generation was replayed without restoring its snapshot state.");
    }


    private static async Task RestoresCheckpointIndexesBeforeJournalReplay()
    {
        using var sourceDirectory = new TemporaryDirectory();
        var sourceStore = new FileAggregateStore(sourceDirectory.Path);
        var originalCommand = Command(Key(), 0, "checkpoint-command", Event("event-a"));
        var originalCommit = await sourceStore.AppendAsync(originalCommand);
        var originalReceipt = originalCommit.Receipt
            ?? throw new InvalidOperationException("The source command did not produce a receipt.");

        var snapshot = AggregateSnapshotCheckpoint.Create(
            Key(), 1, "city.place.snapshot", 1,
            System.Text.Encoding.UTF8.GetBytes("domain state at revision one"));
        var checkpointEntry = new AggregateCheckpointEntry(
            snapshot,
            ["event-a"],
            [new AggregateCheckpointReceipt(
                originalCommand.IdempotencyKey,
                originalCommand.ComputeCanonicalFingerprint(),
                originalReceipt)]);
        var checkpointBytes = AggregateCheckpointSetCodec.Encode(
            new AggregateCheckpointSet([checkpointEntry]));

        using var generationDirectory = new TemporaryDirectory();
        var generationIdentity = Guid.NewGuid();
        var journalName = $"aggregate-events-g{4:D20}-{generationIdentity:N}.journal";
        var checkpointName = $"aggregate-checkpoint-g{4:D20}-{generationIdentity:N}.bin";
        var manifest = new AggregateGenerationManifest(
            4, 9, generationIdentity, journalName,
            checkpointName, AggregateCheckpointSetCodec.SchemaId, 1, 1,
            System.Security.Cryptography.SHA256.HashData(checkpointBytes));
        await File.WriteAllBytesAsync(
            Path.Combine(generationDirectory.Path, journalName),
            AggregateGenerationJournalHeaderCodec.Create(manifest));
        await File.WriteAllBytesAsync(
            Path.Combine(generationDirectory.Path, checkpointName), checkpointBytes);
        await File.WriteAllBytesAsync(
            Path.Combine(generationDirectory.Path, AggregateGenerationManifestCodec.ManifestFileName),
            AggregateGenerationManifestCodec.Encode(manifest));

        var restoredStore = new FileAggregateStore(generationDirectory.Path);
        var restoredHead = await restoredStore.ReadAsync(Key());
        var initialHistory = await restoredStore.ReadHistoryPageAsync(Key(), null, 10);
        var retry = await restoredStore.AppendAsync(originalCommand);
        var duplicate = await restoredStore.AppendAsync(
            Command(Key(), 1, "new-command-same-event", Event("event-a")));
        var suffixCommit = await restoredStore.AppendAsync(
            Command(Key(), 1, "suffix-command", Event("event-b")));
        var reopened = new FileAggregateStore(generationDirectory.Path);
        var reopenedHead = await reopened.ReadAsync(Key());
        var reopenedHistory = await reopened.ReadHistoryPageAsync(Key(), null, 10);

        Require(originalCommit.Status == AggregateAppendStatus.Committed &&
                restoredHead.Revision == 1 && restoredHead.EventCount == 0 &&
                restoredHead.Checkpoint is not null &&
                restoredHead.EarliestRetainedEventRevision == 2 &&
                initialHistory.RetentionEpoch == 9 &&
                initialHistory.EarliestRetainedEventRevision == 2 &&
                retry.Status == AggregateAppendStatus.Replayed &&
                retry.Receipt?.CommitId == originalReceipt.CommitId &&
                duplicate.Status == AggregateAppendStatus.DuplicateEventId &&
                suffixCommit.Status == AggregateAppendStatus.Committed &&
                reopenedHead.Revision == 2 && reopenedHead.EventCount == 1 &&
                reopenedHead.EarliestRetainedEventRevision == 2 &&
                reopenedHistory.Events.Count == 1 &&
                reopenedHistory.Events[0].Event.EventId == "event-b" &&
                reopenedHistory.Events[0].AggregateRevision == 2,
            "Checkpoint recovery did not restore aggregate revision, event-ID uniqueness, idempotency receipts, and the journal suffix boundary.");
    }


    private static async Task CompactsAndPreservesRetryAndSuffixSemantics()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        var firstCommand = Command(Key(), 0, "compact-first", Event("compact-event-a"));
        var secondCommand = Command(Key(), 1, "compact-second", Event("compact-event-b"));
        var first = await store.AppendAsync(firstCommand);
        await store.AppendAsync(secondCommand);
        var oldCursorPage = await store.ReadHistoryPageAsync(Key(), null, 1);
        var checkpoint = AggregateSnapshotCheckpoint.Create(
            Key(), 1, "city.place.snapshot", 1,
            System.Text.Encoding.UTF8.GetBytes("domain snapshot at revision one"));

        var compacted = await store.CompactAsync([checkpoint]);
        var reopened = new FileAggregateStore(directory.Path);
        var head = await reopened.ReadAsync(Key());
        var history = await reopened.ReadHistoryPageAsync(Key(), null, 10);
        var oldCursor = await reopened.ReadHistoryPageAsync(Key(), oldCursorPage.NextCursor, 10);
        var retry = await reopened.AppendAsync(firstCommand);
        var duplicate = await reopened.AppendAsync(
            Command(Key(), 2, "compact-duplicate", Event("compact-event-a")));
        var suffix = await reopened.AppendAsync(
            Command(Key(), 2, "compact-third", Event("compact-event-c")));
        var afterSuffix = new FileAggregateStore(directory.Path);
        var afterSuffixHead = await afterSuffix.ReadAsync(Key());

        Require(first.Status == AggregateAppendStatus.Committed &&
                oldCursorPage.NextCursor is not null &&
                compacted.Status == AggregateCompactionStatus.Committed &&
                compacted.Generation == 1 && compacted.RetentionEpoch == 2 &&
                head.Revision == 2 && head.EventCount == 1 &&
                head.Checkpoint?.CoveredRevision == 1 &&
                head.EarliestRetainedEventRevision == 2 &&
                history.RetentionEpoch == 2 &&
                history.EarliestRetainedEventRevision == 2 &&
                history.Events.Count == 1 &&
                history.Events[0].Event.EventId == "compact-event-b" &&
                oldCursor.Status == AggregateHistoryPageStatus.RetentionGap &&
                oldCursor.Events.Count == 0 &&
                retry.Status == AggregateAppendStatus.Replayed &&
                retry.Receipt?.CommitId == first.Receipt?.CommitId &&
                duplicate.Status == AggregateAppendStatus.DuplicateEventId &&
                suffix.Status == AggregateAppendStatus.Committed &&
                afterSuffixHead.Revision == 3 &&
                afterSuffixHead.EventCount == 2,
            "Compaction did not preserve receipt replay, event-ID uniqueness, cursor retention gaps, and the journal suffix.");
    }

    private static async Task GenerationInstallFaultsSelectOnlyOldOrNewState()
    {
        foreach (var faultPoint in Enum.GetValues<AggregateGenerationInstallPoint>())
        {
            using var directory = new TemporaryDirectory();
            var seedStore = new FileAggregateStore(directory.Path);
            await seedStore.AppendAsync(Command(Key(), 0, "fault-first", Event("fault-event-a")));
            await seedStore.AppendAsync(Command(Key(), 1, "fault-second", Event("fault-event-b")));

            using var child = StartGenerationCrashProcess(directory.Path, faultPoint);
            var standardOutput = child.StandardOutput.ReadToEndAsync();
            var standardError = child.StandardError.ReadToEndAsync();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            var output = await standardOutput;
            var error = await standardError;
            Require(child.ExitCode == 86,
                $"The generation crash child did not terminate at {faultPoint}; exit={child.ExitCode}; stdout={output}; stderr={error}.");

            var recovered = new FileAggregateStore(directory.Path);
            var head = await recovered.ReadAsync(Key());
            var history = await recovered.ReadHistoryPageAsync(Key(), null, 10);
            var committedBeforeFailure = faultPoint == AggregateGenerationInstallPoint.ManifestReplaced;

            if (committedBeforeFailure)
            {
                Require(head.Revision == 2 && head.EventCount == 1 &&
                        head.Checkpoint?.CoveredRevision == 1 &&
                        history.Events.Count == 1 &&
                        history.Events[0].Event.EventId == "fault-event-b" &&
                        history.RetentionEpoch == 2,
                    $"A subprocess termination at {faultPoint} did not recover the complete new generation.");
            }
            else
            {
                Require(head.Revision == 2 && head.EventCount == 2 &&
                        head.Checkpoint is null &&
                        history.Events.Count == 2 &&
                        history.Events[0].Event.EventId == "fault-event-a" &&
                        history.Events[1].Event.EventId == "fault-event-b" &&
                        history.RetentionEpoch == 1,
                    $"A subprocess termination at {faultPoint} did not leave the complete old generation authoritative.");
            }
        }
    }

    public static async Task<int> RunGenerationCrashProcessAsync(string directoryPath, string faultPointName)
    {
        var target = Enum.Parse<AggregateGenerationInstallPoint>(faultPointName, ignoreCase: false);
        var store = new FileAggregateStore(
            directoryPath, null, null,
            point =>
            {
                if (point == target)
                    Environment.Exit(86);
            });
        var checkpoint = AggregateSnapshotCheckpoint.Create(
            Key(), 1, "city.place.snapshot", 1,
            System.Text.Encoding.UTF8.GetBytes("snapshot for subprocess crash matrix"));
        await store.CompactAsync([checkpoint]);
        return 0;
    }

    private static Process StartGenerationCrashProcess(
        string directoryPath,
        AggregateGenerationInstallPoint faultPoint)
    {
        var assemblyPath = typeof(AggregateFileStoreContractChecks).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(assemblyPath);
        start.ArgumentList.Add("--generation-crash-child");
        start.ArgumentList.Add(directoryPath);
        start.ArgumentList.Add(faultPoint.ToString());
        return Process.Start(start)
            ?? throw new InvalidOperationException("Could not start aggregate generation crash child process.");
    }



    private static async Task CompactionPreservesUncheckpointedAggregateHistories()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileAggregateStore(directory.Path);
        var firstKey = Key();
        var secondKey = new AggregateKey("tenant-file-store", "city.place", "place-2");
        await store.AppendAsync(Command(firstKey, 0, "partial-a1", Event("partial-event-a1")));
        await store.AppendAsync(Command(secondKey, 0, "partial-b1", Event("partial-event-b1")));
        await store.AppendAsync(Command(firstKey, 1, "partial-a2", Event("partial-event-a2")));
        var checkpoint = AggregateSnapshotCheckpoint.Create(
            firstKey, 1, "city.place.snapshot", 1,
            System.Text.Encoding.UTF8.GetBytes("first aggregate revision one"));

        var result = await store.CompactAsync([checkpoint]);
        var reopened = new FileAggregateStore(directory.Path);
        var firstHead = await reopened.ReadAsync(firstKey);
        var secondHead = await reopened.ReadAsync(secondKey);
        var firstHistory = await reopened.ReadHistoryPageAsync(firstKey, null, 10);
        var secondHistory = await reopened.ReadHistoryPageAsync(secondKey, null, 10);

        Require(result.Status == AggregateCompactionStatus.Committed &&
                firstHead.Revision == 2 && firstHead.EventCount == 1 &&
                firstHead.Checkpoint?.CoveredRevision == 1 &&
                firstHistory.Events.Count == 1 &&
                firstHistory.Events[0].Event.EventId == "partial-event-a2" &&
                secondHead.Revision == 1 && secondHead.EventCount == 1 &&
                secondHead.Checkpoint is null &&
                secondHistory.Events.Count == 1 &&
                secondHistory.Events[0].Event.EventId == "partial-event-b1",
            "Partial compaction dropped or misordered history for an aggregate without a supplied checkpoint.");
    }


    private static async Task ResolvesOutcomeUnknownCompactionRetryWithoutAnotherGeneration()
    {
        using var directory = new TemporaryDirectory();
        var seed = new FileAggregateStore(directory.Path);
        await seed.AppendAsync(Command(Key(), 0, "ambiguous-first", Event("ambiguous-event-a")));
        await seed.AppendAsync(Command(Key(), 1, "ambiguous-second", Event("ambiguous-event-b")));
        var checkpoint = AggregateSnapshotCheckpoint.Create(
            Key(), 1, "city.place.snapshot", 1,
            System.Text.Encoding.UTF8.GetBytes("ambiguous snapshot at revision one"));

        var uncertainStore = new FileAggregateStore(
            directory.Path, null, null,
            point =>
            {
                if (point == AggregateGenerationInstallPoint.ManifestReplaced)
                    throw new InvalidOperationException("Injected failure after the generation commit point.");
            });
        var uncertain = await uncertainStore.CompactAsync([checkpoint]);
        var resumed = new FileAggregateStore(directory.Path);
        var appended = await resumed.AppendAsync(
            Command(Key(), 2, "ambiguous-third", Event("ambiguous-event-c")));
        var retry = await resumed.CompactAsync([checkpoint]);
        var finalStore = new FileAggregateStore(directory.Path);
        var head = await finalStore.ReadAsync(Key());
        var history = await finalStore.ReadHistoryPageAsync(Key(), null, 10);

        Require(uncertain.Status == AggregateCompactionStatus.OutcomeUnknown &&
                appended.Status == AggregateAppendStatus.Committed &&
                retry.Status == AggregateCompactionStatus.Committed &&
                retry.Generation == 1 && retry.RetentionEpoch == 2 &&
                head.Revision == 3 && head.EventCount == 2 &&
                head.Checkpoint?.CoveredRevision == 1 &&
                history.RetentionEpoch == 2 &&
                history.Events.Select(item => item.Event.EventId)
                    .SequenceEqual(["ambiguous-event-b", "ambiguous-event-c"]),
            "An exact retry after an ambiguous generation switch created another generation or changed retained history.");
    }

}
