using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ServerApp.Core;

namespace ServerApp.FileStore;

/// <summary>
/// Database-free durable event journal for domain-neutral aggregates.
/// One checksummed frame atomically contains the complete command and its idempotency receipt.
/// </summary>
/// <remarks>
/// This durable adapter uses a single exclusive journal lock and append-only history.
/// History pages use signed, process-scoped cursors; a process restart expires outstanding cursors.
/// An incomplete final frame is truncated during recovery; a complete malformed frame fails closed.
/// Snapshots, compaction, and replication remain separate future gates.
/// </remarks>
public sealed class FileAggregateStore : IAggregateStore
{
    private static readonly byte[] JournalMagic = Encoding.ASCII.GetBytes("SWAGJ001");
    private const int HeaderLength = 24;
    private const int ChecksumLength = 32;
    private const int CurrentJournalSchemaVersion = 1;
    private const int MaximumFrameLength = 64 * 1024 * 1024;
    private const int MaximumPayloadLength = 32 * 1024 * 1024;
    private const int MaximumEventsPerCommand = 10_000;
    private const int MaximumProvenanceEntries = 10_000;
    private const int MaximumStringBytes = 1_048_576;
    private const long MaximumJournalLength = 512L * 1024 * 1024;

    private readonly string _directory;
    private readonly string _lockPath;
    private readonly TimeSpan _lockTimeout;
    private readonly AggregateHistoryCursorCodec _cursorCodec;
    private readonly Action<AggregateGenerationInstallPoint>? _generationInstallFault;

    public FileAggregateStore(string directoryPath, TimeSpan? lockTimeout = null, TimeProvider? timeProvider = null)
        : this(directoryPath, lockTimeout, timeProvider, null)
    {
    }

    internal FileAggregateStore(
        string directoryPath,
        TimeSpan? lockTimeout,
        TimeProvider? timeProvider,
        Action<AggregateGenerationInstallPoint>? generationInstallFault)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directory = Path.GetFullPath(directoryPath);
        _lockPath = Path.Combine(_directory, "aggregate-events.lock");
        _lockTimeout = lockTimeout ?? TimeSpan.FromSeconds(10);
        if (_lockTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lockTimeout));
        _cursorCodec = new AggregateHistoryCursorCodec(timeProvider);
        _generationInstallFault = generationInstallFault;
    }

    public async ValueTask<AggregateReadResult> ReadAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        Directory.CreateDirectory(_directory);
        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        var state = RecoverAndLoad(repairTornTail: true);
        if (!state.Aggregates.TryGetValue(key, out var aggregate))
            return new AggregateReadResult(0, 0);
        return new AggregateReadResult(
            aggregate.Revision, aggregate.Events.Count,
            aggregate.Checkpoint, aggregate.EarliestRetainedEventRevision);
    }

    public async ValueTask<AggregateHistoryPage> ReadHistoryPageAsync(
        AggregateKey key,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (pageSize < 1 || pageSize > AggregateHistoryPage.MaximumPageSize)
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        Directory.CreateDirectory(_directory);
        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        var state = RecoverAndLoad(repairTornTail: true);
        var revision = CurrentRevision(state, key);
        var hasAggregate = state.Aggregates.TryGetValue(key, out var aggregate);
        IReadOnlyList<AggregateEventRecord> events = hasAggregate
            ? aggregate!.Events
            : Array.Empty<AggregateEventRecord>();
        var earliestRetainedEventRevision = hasAggregate ? aggregate!.EarliestRetainedEventRevision : 1;

        long startIndex = 0;
        if (cursor is not null)
        {
            var cursorStatus = _cursorCodec.TryRead(
                cursor, key, state.RetentionEpoch, out startIndex);
            if (cursorStatus != AggregateHistoryPageStatus.Success)
                return new AggregateHistoryPage(
                    cursorStatus, revision, state.RetentionEpoch,
                    Array.Empty<AggregateEventRecord>(), null, earliestRetainedEventRevision);
        }

        if (startIndex > events.Count)
            return new AggregateHistoryPage(
                AggregateHistoryPageStatus.CursorInvalid, revision, state.RetentionEpoch,
                Array.Empty<AggregateEventRecord>(), null, earliestRetainedEventRevision);

        var count = Math.Min(pageSize, events.Count - (int)startIndex);
        var pageEvents = Array.AsReadOnly(events.Skip((int)startIndex).Take(count).ToArray());
        var nextIndex = startIndex + count;
        var nextCursor = nextIndex < events.Count
            ? _cursorCodec.Create(key, nextIndex, state.RetentionEpoch)
            : null;
        return new AggregateHistoryPage(
            AggregateHistoryPageStatus.Success, revision, state.RetentionEpoch,
            pageEvents, nextCursor, earliestRetainedEventRevision);
    }

    public async ValueTask<AggregateAppendResult> AppendAsync(
        AggregateAppendCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        Directory.CreateDirectory(_directory);
        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var state = RecoverAndLoad(repairTornTail: true);

        // Resolve a durable receipt before checking the caller's now-potentially-stale revision.
        if (state.Receipts.TryGetValue((command.Key, command.IdempotencyKey), out var prior))
        {
            if (!CryptographicOperations.FixedTimeEquals(prior.Fingerprint, command.ComputeCanonicalFingerprint()))
                return new AggregateAppendResult(
                    AggregateAppendStatus.IdempotencyConflict, null, CurrentRevision(state, command.Key));
            return new AggregateAppendResult(
                AggregateAppendStatus.Replayed,
                prior.Receipt with { WasReplayed = true },
                CurrentRevision(state, command.Key));
        }

        var currentRevision = CurrentRevision(state, command.Key);
        if (currentRevision != command.ExpectedRevision)
            return new AggregateAppendResult(
                AggregateAppendStatus.RevisionConflict, null, currentRevision);

        if (state.Aggregates.TryGetValue(command.Key, out var existing) &&
            command.Events.Any(item => existing.EventIds.Contains(item.EventId)))
            return new AggregateAppendResult(
                AggregateAppendStatus.DuplicateEventId, null, currentRevision);

        var committedRevision = checked(currentRevision + 1);
        var frame = EncodeFrame(command, committedRevision);
        var currentJournalLength = File.Exists(state.JournalPath) ? new FileInfo(state.JournalPath).Length : 0;
        if (checked(currentJournalLength + frame.Length) > MaximumJournalLength)
            throw new IOException("The aggregate journal reached its configured size limit; compact eligible history before appending.");
        cancellationToken.ThrowIfCancellationRequested();

        var writeStarted = false;
        var durable = false;
        try
        {
            await using (var stream = new FileStream(
                state.JournalPath, FileMode.Append, FileAccess.Write, FileShare.Read,
                bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                // Once writing begins, finish the write and durability barrier independently of
                // caller cancellation. A cancellation must not disguise a committed command.
                writeStarted = true;
                await stream.WriteAsync(frame, CancellationToken.None).ConfigureAwait(false);
                await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
                durable = true;
            }
        }
        catch when (durable)
        {
            // The durability barrier has passed; disposal failure cannot reverse the commit.
            return new AggregateAppendResult(
                AggregateAppendStatus.Committed,
                CreateReceipt(command, committedRevision),
                committedRevision);
        }
        catch when (writeStarted)
        {
            // The frame may or may not have crossed the filesystem durability boundary.
            // Resolve only by retrying this exact command with the same idempotency key.
            return new AggregateAppendResult(
                AggregateAppendStatus.OutcomeUnknown, null, currentRevision);
        }

        ApplyCommittedCommand(state, command, committedRevision);
        var receipt = state.Receipts[(command.Key, command.IdempotencyKey)].Receipt;
        return new AggregateAppendResult(
            AggregateAppendStatus.Committed, receipt, committedRevision);
    }


    /// <summary>
    /// Compacts aggregate prefixes into domain-supplied opaque checkpoints and installs a new
    /// immutable journal generation. Old generation files are retained; only the active manifest
    /// is switched. A post-switch failure is reported as OutcomeUnknown.
    /// </summary>
    public async ValueTask<AggregateCompactionResult> CompactAsync(
        IEnumerable<AggregateSnapshotCheckpoint> checkpoints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoints);
        var requestedSnapshots = checkpoints.ToArray();
        if (requestedSnapshots.Length == 0)
            throw new ArgumentException("Compaction requires at least one domain-supplied checkpoint.", nameof(checkpoints));

        Directory.CreateDirectory(_directory);
        await using var fileLock = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var activeGeneration = AggregateGenerationManifestCodec.ResolveActive(_directory);
        var state = RecoverGeneration(activeGeneration, repairTornTail: true);

        var requestedByKey = new Dictionary<AggregateKey, AggregateSnapshotCheckpoint>();
        foreach (var snapshot in requestedSnapshots)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            if (!state.Aggregates.TryGetValue(snapshot.Key, out var aggregate))
                throw new InvalidDataException("A compaction checkpoint references an aggregate with no committed state.");
            snapshot.ValidateFor(snapshot.Key, aggregate.Revision);
            if (aggregate.Checkpoint is not null &&
                snapshot.CoveredRevision < aggregate.Checkpoint.CoveredRevision)
                throw new InvalidDataException("A compaction checkpoint cannot move an aggregate's covered revision backward.");
            if (!requestedByKey.TryAdd(snapshot.Key, snapshot))
                throw new InvalidDataException("A compaction request contains duplicate aggregate checkpoints.");
        }

        var effectiveSnapshots = new Dictionary<AggregateKey, AggregateSnapshotCheckpoint>();
        var checkpointEntries = new List<AggregateCheckpointEntry>();
        foreach (var (key, aggregate) in state.Aggregates)
        {
            var snapshot = requestedByKey.TryGetValue(key, out var requested)
                ? requested
                : aggregate.Checkpoint;
            if (snapshot is null)
                continue;

            snapshot.ValidateFor(key, aggregate.Revision);
            var indexedEventIds = new HashSet<string>(aggregate.CheckpointEventIds, StringComparer.Ordinal);
            foreach (var record in aggregate.Events)
            {
                if (record.AggregateRevision <= snapshot.CoveredRevision)
                    indexedEventIds.Add(record.Event.EventId);
            }

            var retainedReceipts = state.Receipts
                .Where(pair => pair.Key.Key == key && pair.Value.Receipt.CommittedRevision <= snapshot.CoveredRevision)
                .Select(pair => new AggregateCheckpointReceipt(
                    pair.Key.IdempotencyKey,
                    pair.Value.Fingerprint,
                    pair.Value.Receipt))
                .ToArray();

            checkpointEntries.Add(new AggregateCheckpointEntry(snapshot, indexedEventIds, retainedReceipts));
            effectiveSnapshots.Add(key, snapshot);
        }

        if (checkpointEntries.Count == 0)
            throw new InvalidDataException("Compaction did not produce any checkpoint entries.");

        var checkpointSet = new AggregateCheckpointSet(checkpointEntries);
        var checkpointBytes = AggregateCheckpointSetCodec.Encode(checkpointSet);
        var maximumCoveredRevision = checkpointEntries.Max(entry => entry.Snapshot.CoveredRevision);
        var generation = checked(state.Generation + 1);
        var retentionEpoch = checked(state.RetentionEpoch + 1);
        var journalIdentity = Guid.NewGuid();
        var journalFileName = $"aggregate-events-g{generation:D20}-{journalIdentity:N}.journal";
        var checkpointFileName = $"aggregate-checkpoint-g{generation:D20}-{journalIdentity:N}.bin";
        var manifest = new AggregateGenerationManifest(
            generation,
            retentionEpoch,
            journalIdentity,
            journalFileName,
            checkpointFileName,
            AggregateCheckpointSetCodec.SchemaId,
            1,
            maximumCoveredRevision,
            SHA256.HashData(checkpointBytes));

        using var journalStream = new MemoryStream();
        var journalHeader = AggregateGenerationJournalHeaderCodec.Create(manifest);
        journalStream.Write(journalHeader);
        foreach (var committed in state.CommittedCommands)
        {
            if (effectiveSnapshots.TryGetValue(committed.Command.Key, out var snapshot) &&
                committed.Revision <= snapshot.CoveredRevision)
                continue;
            var frame = EncodeFrame(committed.Command, committed.Revision);
            journalStream.Write(frame);
        }

        var journalBytes = journalStream.ToArray();
        if (journalBytes.Length > MaximumJournalLength)
            throw new IOException("The compacted aggregate journal still exceeds its configured size limit.");

        // Resolve an OutcomeUnknown retry without creating another generation. Exact checkpoint
        // bytes plus the complete suffix journal identify the already-installed logical result.
        if (activeGeneration.CheckpointPath is not null &&
            activeGeneration.CheckpointSchemaId == AggregateCheckpointSetCodec.SchemaId &&
            activeGeneration.CheckpointSchemaVersion == 1 &&
            activeGeneration.CheckpointRevision == maximumCoveredRevision &&
            File.ReadAllBytes(activeGeneration.CheckpointPath).AsSpan().SequenceEqual(checkpointBytes) &&
            File.ReadAllBytes(activeGeneration.JournalPath).AsSpan(AggregateGenerationJournalHeaderCodec.HeaderLength)
                .SequenceEqual(journalBytes.AsSpan(AggregateGenerationJournalHeaderCodec.HeaderLength)))
        {
            return new AggregateCompactionResult(
                AggregateCompactionStatus.Committed,
                state.Generation,
                state.RetentionEpoch);
        }

        var checkpointPath = Path.Combine(_directory, checkpointFileName);
        var journalPath = Path.Combine(_directory, journalFileName);
        var manifestPath = Path.Combine(_directory, AggregateGenerationManifestCodec.ManifestFileName);
        var checkpointTempPath = checkpointPath + $".tmp-{Guid.NewGuid():N}";
        var journalTempPath = journalPath + $".tmp-{Guid.NewGuid():N}";
        var manifestTempPath = manifestPath + $".tmp-{Guid.NewGuid():N}";
        var manifestSwitched = false;

        try
        {
            await WriteGenerationFileAsync(
                checkpointTempPath, checkpointBytes,
                AggregateGenerationInstallPoint.CheckpointTempCreated,
                AggregateGenerationInstallPoint.CheckpointFlushed).ConfigureAwait(false);
            await WriteGenerationFileAsync(
                journalTempPath, journalBytes,
                AggregateGenerationInstallPoint.JournalTempCreated,
                AggregateGenerationInstallPoint.JournalFlushed).ConfigureAwait(false);

            File.Move(checkpointTempPath, checkpointPath);
            _generationInstallFault?.Invoke(AggregateGenerationInstallPoint.CheckpointInstalled);
            File.Move(journalTempPath, journalPath);
            _generationInstallFault?.Invoke(AggregateGenerationInstallPoint.JournalInstalled);

            var manifestBytes = AggregateGenerationManifestCodec.Encode(manifest);
            await WriteGenerationFileAsync(
                manifestTempPath, manifestBytes,
                AggregateGenerationInstallPoint.ManifestTempCreated,
                AggregateGenerationInstallPoint.ManifestFlushed).ConfigureAwait(false);

            var candidate = AggregateGenerationManifestCodec.ResolveCandidate(_directory, manifest);
            var candidateState = RecoverGeneration(candidate, repairTornTail: false);
            ValidateCompactionCandidate(state, candidateState);
            _generationInstallFault?.Invoke(AggregateGenerationInstallPoint.CandidateValidated);

            File.Move(manifestTempPath, manifestPath, overwrite: true);
            manifestSwitched = true;
            _generationInstallFault?.Invoke(AggregateGenerationInstallPoint.ManifestReplaced);

            return new AggregateCompactionResult(
                AggregateCompactionStatus.Committed, generation, retentionEpoch);
        }
        catch when (manifestSwitched)
        {
            // The active manifest is the single generation commit point. A later failure cannot
            // roll it back safely; the caller must resolve the outcome by reading the active store.
            return new AggregateCompactionResult(
                AggregateCompactionStatus.OutcomeUnknown, generation, retentionEpoch);
        }
    }

    private async Task WriteGenerationFileAsync(
        string path,
        byte[] bytes,
        AggregateGenerationInstallPoint createdPoint,
        AggregateGenerationInstallPoint flushedPoint)
    {
        await using var stream = new FileStream(
            path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        _generationInstallFault?.Invoke(createdPoint);
        await stream.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
        await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
        _generationInstallFault?.Invoke(flushedPoint);
    }

    private static void ValidateCompactionCandidate(StoreState original, StoreState candidate)
    {
        if (original.Aggregates.Count != candidate.Aggregates.Count ||
            original.Receipts.Count != candidate.Receipts.Count)
            throw new InvalidDataException("The candidate aggregate generation changed aggregate or receipt cardinality.");

        foreach (var (key, originalAggregate) in original.Aggregates)
        {
            if (!candidate.Aggregates.TryGetValue(key, out var candidateAggregate) ||
                candidateAggregate.Revision != originalAggregate.Revision ||
                !candidateAggregate.EventIds.SetEquals(originalAggregate.EventIds))
                throw new InvalidDataException("The candidate aggregate generation changed revision or event-ID identity.");
        }

        foreach (var (key, originalReceipt) in original.Receipts)
        {
            if (!candidate.Receipts.TryGetValue(key, out var candidateReceipt) ||
                !CryptographicOperations.FixedTimeEquals(originalReceipt.Fingerprint, candidateReceipt.Fingerprint) ||
                originalReceipt.Receipt.CommitId != candidateReceipt.Receipt.CommitId ||
                originalReceipt.Receipt.CommittedRevision != candidateReceipt.Receipt.CommittedRevision ||
                !originalReceipt.Receipt.EventIds.SequenceEqual(candidateReceipt.Receipt.EventIds))
                throw new InvalidDataException("The candidate aggregate generation changed an idempotency receipt.");
        }
    }

    private sealed class AggregateState
    {
        public long Revision { get; set; }
        public AggregateSnapshotCheckpoint? Checkpoint { get; set; }
        public long EarliestRetainedEventRevision { get; set; } = 1;
        public List<AggregateEventRecord> Events { get; } = [];
        public HashSet<string> EventIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> CheckpointEventIds { get; } = new(StringComparer.Ordinal);
    }

    private sealed class StoreState
    {
        public long Generation { get; init; }
        public long RetentionEpoch { get; set; } = 1;
        public string JournalPath { get; init; } = string.Empty;
        public bool IsLegacyGeneration { get; init; }
        public Dictionary<AggregateKey, AggregateState> Aggregates { get; } = [];
        public Dictionary<(AggregateKey Key, string IdempotencyKey), IdempotencyRecord> Receipts { get; } = [];
        public List<CommittedAggregateCommand> CommittedCommands { get; } = [];
    }

    private sealed record IdempotencyRecord(byte[] Fingerprint, AggregateCommitReceipt Receipt);
    private sealed record CommittedAggregateCommand(AggregateAppendCommand Command, long Revision);

    private StoreState RecoverAndLoad(bool repairTornTail) =>
        RecoverGeneration(AggregateGenerationManifestCodec.ResolveActive(_directory), repairTornTail);

    private StoreState RecoverGeneration(
        AggregateGenerationDescriptor activeGeneration,
        bool repairTornTail)
    {
        var state = new StoreState
        {
            Generation = activeGeneration.Generation,
            RetentionEpoch = activeGeneration.RetentionEpoch,
            JournalPath = activeGeneration.JournalPath,
            IsLegacyGeneration = activeGeneration.IsLegacy
        };
        if (activeGeneration.CheckpointPath is not null)
        {
            if (activeGeneration.CheckpointSchemaId != AggregateCheckpointSetCodec.SchemaId ||
                activeGeneration.CheckpointSchemaVersion != 1)
                throw new NotSupportedException("The active aggregate checkpoint set schema is not supported.");

            var checkpointSet = AggregateCheckpointSetCodec.Decode(
                File.ReadAllBytes(activeGeneration.CheckpointPath));
            var maximumCoveredRevision = checkpointSet.Entries.Max(entry => entry.Snapshot.CoveredRevision);
            if (activeGeneration.CheckpointRevision != maximumCoveredRevision)
                throw new InvalidDataException("The active manifest checkpoint revision does not match its checkpoint set.");

            foreach (var entry in checkpointSet.Entries)
            {
                var snapshot = entry.Snapshot;
                var aggregate = new AggregateState
                {
                    Revision = snapshot.CoveredRevision,
                    Checkpoint = snapshot,
                    EarliestRetainedEventRevision = checked(snapshot.CoveredRevision + 1)
                };
                aggregate.EventIds.UnionWith(entry.EventIds);
                aggregate.CheckpointEventIds.UnionWith(entry.EventIds);
                state.Aggregates.Add(snapshot.Key, aggregate);

                foreach (var receipt in entry.Receipts)
                {
                    var receiptKey = (snapshot.Key, receipt.IdempotencyKey);
                    state.Receipts.Add(
                        receiptKey,
                        new IdempotencyRecord(
                            receipt.Fingerprint.ToArray(),
                            receipt.Receipt));
                }
            }
        }
        if (!File.Exists(state.JournalPath)) return state;

        var journal = new FileInfo(state.JournalPath);
        if (journal.Length > MaximumJournalLength)
            throw new InvalidDataException("The aggregate journal exceeds the configured recovery limit.");
        var bytes = File.ReadAllBytes(state.JournalPath);
        var offset = state.IsLegacyGeneration ? 0 : AggregateGenerationJournalHeaderCodec.HeaderLength;
        if (offset > bytes.Length)
            throw new InvalidDataException("The manifested aggregate journal is shorter than its generation header.");

        while (offset < bytes.Length)
        {
            var remaining = bytes.Length - offset;
            if (remaining < HeaderLength)
            {
                RepairTail(repairTornTail, offset, state.JournalPath);
                break;
            }

            var span = bytes.AsSpan(offset);
            if (!span[..8].SequenceEqual(JournalMagic))
                throw new InvalidDataException($"Aggregate journal framing is invalid at byte offset {offset}.");

            var schemaVersion = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(8, 4));
            var frameRevision = BinaryPrimitives.ReadInt64LittleEndian(span.Slice(12, 8));
            var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(20, 4));
            if (schemaVersion != CurrentJournalSchemaVersion)
                throw new NotSupportedException($"Aggregate journal schema {schemaVersion} is not supported.");
            if (frameRevision <= 0)
                throw new InvalidDataException("An aggregate journal frame revision must be positive.");
            if (payloadLength <= 0 || payloadLength > MaximumFrameLength)
                throw new InvalidDataException($"Aggregate journal payload length is invalid at byte offset {offset}.");

            var frameLength = checked((long)HeaderLength + payloadLength + ChecksumLength);
            if (frameLength > remaining)
            {
                RepairTail(repairTornTail, offset, state.JournalPath);
                break;
            }

            var frame = span[..(int)frameLength];
            var expectedChecksum = SHA256.HashData(frame[..(HeaderLength + payloadLength)]);
            if (!CryptographicOperations.FixedTimeEquals(
                    expectedChecksum, frame.Slice(HeaderLength + payloadLength, ChecksumLength)))
                throw new InvalidDataException($"Aggregate journal checksum failed at byte offset {offset}.");

            var command = DecodeCommand(frame.Slice(HeaderLength, payloadLength), frameRevision);
            var currentRevision = CurrentRevision(state, command.Key);
            if (frameRevision != checked(command.ExpectedRevision + 1) ||
                currentRevision != command.ExpectedRevision)
                throw new InvalidDataException("Aggregate journal revisions are not a contiguous compare-and-swap history.");

            if (state.Receipts.ContainsKey((command.Key, command.IdempotencyKey)))
                throw new InvalidDataException("The aggregate journal contains a duplicate idempotency receipt.");

            if (state.Aggregates.TryGetValue(command.Key, out var aggregate) &&
                command.Events.Any(item => aggregate.EventIds.Contains(item.EventId)))
                throw new InvalidDataException("The aggregate journal reuses an event ID within retained history.");

            ApplyCommittedCommand(state, command, frameRevision);
            offset += (int)frameLength;
        }

        // A prior writer may have returned OutcomeUnknown after its flush failed.
        // Before any read or retry exposes the recovered receipt, force all validated
        // journal bytes through the filesystem durability barrier.
        using (var durabilityConfirmation = new FileStream(
            state.JournalPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            durabilityConfirmation.Flush(flushToDisk: true);

        return state;
    }

    private static void RepairTail(bool repairTornTail, long validLength, string journalPath)
    {
        if (!repairTornTail)
            throw new InvalidDataException("The aggregate journal ends with an incomplete frame.");
        using var stream = new FileStream(journalPath, FileMode.Open, FileAccess.Write, FileShare.Read);
        stream.SetLength(validLength);
        stream.Flush(flushToDisk: true);
    }

    private async ValueTask<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    _lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                    bufferSize: 1, FileOptions.Asynchronous);
            }
            catch (IOException)
            {
                if (Stopwatch.GetElapsedTime(started) >= _lockTimeout)
                    throw new TimeoutException("Timed out waiting for the aggregate journal's exclusive writer lock.");
                await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static long CurrentRevision(StoreState state, AggregateKey key) =>
        state.Aggregates.TryGetValue(key, out var aggregate) ? aggregate.Revision : 0;

    private static void ApplyCommittedCommand(
        StoreState state,
        AggregateAppendCommand command,
        long committedRevision)
    {
        if (!state.Aggregates.TryGetValue(command.Key, out var aggregate))
        {
            aggregate = new AggregateState();
            state.Aggregates.Add(command.Key, aggregate);
        }

        for (var ordinal = 0; ordinal < command.Events.Count; ordinal++)
        {
            var item = command.Events[ordinal];
            aggregate.Events.Add(new AggregateEventRecord(item, committedRevision, ordinal));
            aggregate.EventIds.Add(item.EventId);
        }
        aggregate.Revision = committedRevision;
        state.Receipts.Add(
            (command.Key, command.IdempotencyKey),
            new IdempotencyRecord(command.ComputeCanonicalFingerprint(), CreateReceipt(command, committedRevision)));
        state.CommittedCommands.Add(new CommittedAggregateCommand(command, committedRevision));
    }

    private static AggregateCommitReceipt CreateReceipt(
        AggregateAppendCommand command,
        long committedRevision)
    {
        var identity = string.Join("\n",
            command.Key.Scope,
            command.Key.AggregateType,
            command.Key.AggregateId,
            committedRevision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            command.IdempotencyKey);
        var commitId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant();
        return new AggregateCommitReceipt(
            command.Key,
            command.IdempotencyKey,
            committedRevision,
            commitId,
            Array.AsReadOnly(command.Events.Select(item => item.EventId).ToArray()),
            false);
    }

    private static byte[] EncodeFrame(AggregateAppendCommand command, long committedRevision)
    {
        using var payloadStream = new MemoryStream();
        using (var writer = new BinaryWriter(payloadStream, Encoding.UTF8, leaveOpen: true))
        {
            WriteString(writer, command.Key.Scope);
            WriteString(writer, command.Key.AggregateType);
            WriteString(writer, command.Key.AggregateId);
            writer.Write(command.ExpectedRevision);
            WriteString(writer, command.IdempotencyKey);
            writer.Write(command.Events.Count);
            foreach (var item in command.Events)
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
                var payload = item.CanonicalPayload.ToArray();
                if (payload.Length > MaximumPayloadLength)
                    throw new InvalidDataException("An aggregate event payload exceeds the configured limit.");
                writer.Write(payload.Length);
                writer.Write(payload);
            }
        }

        var payloadBytes = payloadStream.ToArray();
        if (payloadBytes.Length > MaximumFrameLength)
            throw new InvalidDataException("An aggregate append frame exceeds the configured limit.");

        var frame = new byte[checked(HeaderLength + payloadBytes.Length + ChecksumLength)];
        JournalMagic.CopyTo(frame, 0);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8, 4), CurrentJournalSchemaVersion);
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(12, 8), committedRevision);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(20, 4), payloadBytes.Length);
        payloadBytes.CopyTo(frame, HeaderLength);
        SHA256.HashData(frame.AsSpan(0, HeaderLength + payloadBytes.Length))
            .CopyTo(frame.AsSpan(HeaderLength + payloadBytes.Length, ChecksumLength));
        return frame;
    }

    private static AggregateAppendCommand DecodeCommand(ReadOnlySpan<byte> payload, long frameRevision)
    {
        using var stream = new MemoryStream(payload.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
        var key = new AggregateKey(ReadString(reader), ReadString(reader), ReadString(reader));
        var expectedRevision = reader.ReadInt64();
        var idempotencyKey = ReadString(reader);
        var eventCount = ReadBoundedCount(reader, MaximumEventsPerCommand, allowZero: false);
        var events = new AggregateEventDraft[eventCount];

        for (var index = 0; index < eventCount; index++)
        {
            var eventId = ReadString(reader);
            var eventType = ReadString(reader);
            var schemaId = ReadString(reader);
            var schemaVersion = reader.ReadInt32();
            var occurredAt = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
            var actorReference = ReadString(reader);
            var correlationId = ReadNullableString(reader);
            var causationId = ReadNullableString(reader);
            var provenanceCount = ReadBoundedCount(reader, MaximumProvenanceEntries, allowZero: true);
            var provenance = new AggregateDependencyRevision[provenanceCount];
            for (var dependencyIndex = 0; dependencyIndex < provenanceCount; dependencyIndex++)
                provenance[dependencyIndex] = new AggregateDependencyRevision(ReadString(reader), reader.ReadInt64());

            var payloadLength = reader.ReadInt32();
            if (payloadLength < 0 || payloadLength > MaximumPayloadLength)
                throw new InvalidDataException("An aggregate event payload length is invalid.");
            var eventPayload = reader.ReadBytes(payloadLength);
            if (eventPayload.Length != payloadLength)
                throw new EndOfStreamException("An aggregate event payload is truncated.");

            events[index] = new AggregateEventDraft(
                eventId, eventType, schemaId, schemaVersion, occurredAt,
                actorReference, correlationId, causationId, provenance, eventPayload);
        }

        if (stream.Position != stream.Length)
            throw new InvalidDataException("An aggregate journal frame contains trailing payload bytes.");

        var command = new AggregateAppendCommand(key, expectedRevision, idempotencyKey, events);
        if (frameRevision != checked(expectedRevision + 1))
            throw new InvalidDataException("An aggregate frame revision does not match its expected revision.");
        return command;
    }

    private static int ReadBoundedCount(BinaryReader reader, int maximum, bool allowZero)
    {
        var count = reader.ReadInt32();
        if (count < (allowZero ? 0 : 1) || count > maximum)
            throw new InvalidDataException($"An aggregate journal collection count is invalid: {count}.");
        return count;
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length == 0 || bytes.Length > MaximumStringBytes)
            throw new InvalidDataException("An aggregate journal string has an invalid encoded length.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length <= 0 || length > MaximumStringBytes)
            throw new InvalidDataException($"An aggregate journal string length is invalid: {length}.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException("An aggregate journal string is truncated.");
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static void WriteNullableString(BinaryWriter writer, string? value)
    {
        writer.Write(value is not null);
        if (value is not null) WriteString(writer, value);
    }

    private static string? ReadNullableString(BinaryReader reader) =>
        reader.ReadBoolean() ? ReadString(reader) : null;
}
