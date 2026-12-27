using System.Security.Cryptography;
using System.Text;
using ServerApp.Core;

namespace ServerApp.FileStore;

internal sealed class AggregateCheckpointReceipt
{
    private readonly byte[] _fingerprint;

    public AggregateCheckpointReceipt(
        string idempotencyKey,
        ReadOnlySpan<byte> fingerprint,
        AggregateCommitReceipt receipt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (fingerprint.Length != 32)
            throw new ArgumentException("A canonical command fingerprint must be a SHA-256 value.", nameof(fingerprint));
        Receipt = receipt ?? throw new ArgumentNullException(nameof(receipt));
        IdempotencyKey = idempotencyKey;
        _fingerprint = fingerprint.ToArray();
    }

    public string IdempotencyKey { get; }
    public ReadOnlyMemory<byte> Fingerprint => _fingerprint.ToArray();
    public AggregateCommitReceipt Receipt { get; }
}

internal sealed class AggregateCheckpointEntry
{
    public AggregateCheckpointEntry(
        AggregateSnapshotCheckpoint snapshot,
        IEnumerable<string> eventIds,
        IEnumerable<AggregateCheckpointReceipt> receipts)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        var ids = (eventIds ?? throw new ArgumentNullException(nameof(eventIds))).ToArray();
        if (ids.Any(string.IsNullOrWhiteSpace) ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new InvalidDataException("Checkpoint event IDs must be non-empty and unique.");
        var idSet = ids.ToHashSet(StringComparer.Ordinal);

        var receiptArray = (receipts ?? throw new ArgumentNullException(nameof(receipts))).ToArray();
        if (receiptArray.Select(x => x.IdempotencyKey).Distinct(StringComparer.Ordinal).Count() != receiptArray.Length)
            throw new InvalidDataException("Checkpoint idempotency keys must be unique within an aggregate.");
        foreach (var item in receiptArray)
        {
            if (item.Receipt.Key != snapshot.Key ||
                item.Receipt.IdempotencyKey != item.IdempotencyKey ||
                item.Receipt.CommittedRevision <= 0 ||
                item.Receipt.CommittedRevision > snapshot.CoveredRevision ||
                item.Receipt.WasReplayed ||
                item.Receipt.EventIds.Count == 0 ||
                item.Receipt.EventIds.Any(id => !idSet.Contains(id)) ||
                item.Receipt.EventIds.Distinct(StringComparer.Ordinal).Count() != item.Receipt.EventIds.Count)
                throw new InvalidDataException("A checkpoint receipt is inconsistent with its aggregate snapshot or event-ID index.");
        }

        EventIds = Array.AsReadOnly(ids);
        Receipts = Array.AsReadOnly(receiptArray);
        Snapshot.ValidateFor(snapshot.Key, snapshot.CoveredRevision);
    }

    public AggregateSnapshotCheckpoint Snapshot { get; }
    public IReadOnlyList<string> EventIds { get; }
    public IReadOnlyList<AggregateCheckpointReceipt> Receipts { get; }
}

internal sealed class AggregateCheckpointSet
{
    public AggregateCheckpointSet(IEnumerable<AggregateCheckpointEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var snapshot = entries.ToArray();
        if (snapshot.Length == 0)
            throw new InvalidDataException("An aggregate checkpoint set cannot be empty.");
        if (snapshot.Select(x => x.Snapshot.Key).Distinct().Count() != snapshot.Length)
            throw new InvalidDataException("An aggregate checkpoint set cannot contain duplicate aggregate identities.");
        Entries = Array.AsReadOnly(snapshot);
    }

    public IReadOnlyList<AggregateCheckpointEntry> Entries { get; }
}

/// <summary>
/// Versioned, checksummed container for domain-opaque snapshots and the storage indexes required
/// to preserve event-ID uniqueness and idempotent retries after journal compaction.
/// </summary>
internal static class AggregateCheckpointSetCodec
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SWAGC001");
    private const int SchemaVersion = 1;
    private const int ChecksumLength = 32;
    private const int MaximumFileLength = 512 * 1024 * 1024;
    private const int MaximumStringLength = 1_048_576;
    private const int MaximumEntries = 100_000;
    private const int MaximumIndexEntries = 1_000_000;

    public const string SchemaId = "serverapp.aggregate-checkpoint-set";

    public static byte[] Encode(AggregateCheckpointSet checkpointSet)
    {
        ArgumentNullException.ThrowIfNull(checkpointSet);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(SchemaVersion);
            writer.Write(checkpointSet.Entries.Count);
            foreach (var entry in checkpointSet.Entries)
            {
                var snapshot = entry.Snapshot;
                snapshot.ValidateFor(snapshot.Key, snapshot.CoveredRevision);
                WriteString(writer, snapshot.Key.Scope);
                WriteString(writer, snapshot.Key.AggregateType);
                WriteString(writer, snapshot.Key.AggregateId);
                writer.Write(snapshot.CoveredRevision);
                WriteString(writer, snapshot.SchemaId);
                writer.Write(snapshot.SchemaVersion);
                var payload = snapshot.CanonicalPayload.ToArray();
                if (payload.Length > AggregateSnapshotCheckpoint.MaximumPayloadLength)
                    throw new InvalidDataException("A domain checkpoint payload exceeds the configured size limit.");
                writer.Write(payload.Length);
                writer.Write(payload);
                writer.Write(snapshot.Checksum.ToArray());

                if (entry.EventIds.Count > MaximumIndexEntries || entry.Receipts.Count > MaximumIndexEntries)
                    throw new InvalidDataException("A checkpoint storage index exceeds the configured entry limit.");
                writer.Write(entry.EventIds.Count);
                foreach (var eventId in entry.EventIds) WriteString(writer, eventId);
                writer.Write(entry.Receipts.Count);
                foreach (var receipt in entry.Receipts)
                {
                    WriteString(writer, receipt.IdempotencyKey);
                    writer.Write(receipt.Fingerprint.ToArray());
                    writer.Write(receipt.Receipt.CommittedRevision);
                    WriteString(writer, receipt.Receipt.CommitId);
                    writer.Write(receipt.Receipt.EventIds.Count);
                    foreach (var eventId in receipt.Receipt.EventIds) WriteString(writer, eventId);
                }
            }
        }

        var body = stream.ToArray();
        if (body.Length + ChecksumLength > MaximumFileLength)
            throw new InvalidDataException("The aggregate checkpoint set exceeds the configured file-size limit.");
        var encoded = new byte[body.Length + ChecksumLength];
        body.CopyTo(encoded, 0);
        SHA256.HashData(body).CopyTo(encoded.AsSpan(body.Length));
        return encoded;
    }

    public static AggregateCheckpointSet Decode(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length < Magic.Length + sizeof(int) + sizeof(int) + ChecksumLength ||
            encoded.Length > MaximumFileLength)
            throw new InvalidDataException("The aggregate checkpoint set has an invalid length.");

        var body = encoded[..^ChecksumLength];
        var expectedDigest = SHA256.HashData(body);
        if (!CryptographicOperations.FixedTimeEquals(expectedDigest, encoded[^ChecksumLength..]))
            throw new InvalidDataException("The aggregate checkpoint set checksum is invalid.");

        using var stream = new MemoryStream(body.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, new UTF8Encoding(false, true), leaveOpen: false);
        if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException("The aggregate checkpoint set magic is invalid.");
        var schema = reader.ReadInt32();
        if (schema != SchemaVersion)
            throw new NotSupportedException($"Aggregate checkpoint set schema {schema} is not supported.");

        var entryCount = ReadCount(reader, MaximumEntries, allowZero: false);
        var entries = new AggregateCheckpointEntry[entryCount];
        for (var entryIndex = 0; entryIndex < entryCount; entryIndex++)
        {
            var key = new AggregateKey(ReadString(reader), ReadString(reader), ReadString(reader));
            var coveredRevision = reader.ReadInt64();
            var schemaId = ReadString(reader);
            var schemaVersion = reader.ReadInt32();
            var payloadLength = ReadCount(reader, AggregateSnapshotCheckpoint.MaximumPayloadLength, allowZero: true);
            var payload = reader.ReadBytes(payloadLength);
            if (payload.Length != payloadLength)
                throw new EndOfStreamException("An aggregate checkpoint payload is truncated.");
            var payloadDigest = reader.ReadBytes(ChecksumLength);
            if (payloadDigest.Length != ChecksumLength)
                throw new EndOfStreamException("An aggregate checkpoint payload digest is truncated.");
            var checkpoint = new AggregateSnapshotCheckpoint(
                key, coveredRevision, schemaId, schemaVersion, payload, payloadDigest);

            var eventCount = ReadCount(reader, MaximumIndexEntries, allowZero: false);
            var eventIds = new string[eventCount];
            for (var eventIndex = 0; eventIndex < eventCount; eventIndex++)
                eventIds[eventIndex] = ReadString(reader);

            var receiptCount = ReadCount(reader, MaximumIndexEntries, allowZero: false);
            var receipts = new AggregateCheckpointReceipt[receiptCount];
            for (var receiptIndex = 0; receiptIndex < receiptCount; receiptIndex++)
            {
                var idempotencyKey = ReadString(reader);
                var fingerprint = reader.ReadBytes(ChecksumLength);
                if (fingerprint.Length != ChecksumLength)
                    throw new EndOfStreamException("An aggregate idempotency fingerprint is truncated.");
                var committedRevision = reader.ReadInt64();
                var commitId = ReadString(reader);
                var receiptEventCount = ReadCount(reader, MaximumIndexEntries, allowZero: false);
                var receiptEventIds = new string[receiptEventCount];
                for (var eventIndex = 0; eventIndex < receiptEventCount; eventIndex++)
                    receiptEventIds[eventIndex] = ReadString(reader);
                var receipt = new AggregateCommitReceipt(
                    key, idempotencyKey, committedRevision, commitId,
                    Array.AsReadOnly(receiptEventIds), false);
                receipts[receiptIndex] = new AggregateCheckpointReceipt(
                    idempotencyKey, fingerprint, receipt);
            }

            entries[entryIndex] = new AggregateCheckpointEntry(checkpoint, eventIds, receipts);
        }

        if (stream.Position != stream.Length)
            throw new InvalidDataException("The aggregate checkpoint set contains trailing bytes.");
        return new AggregateCheckpointSet(entries);
    }

    private static int ReadCount(BinaryReader reader, int maximum, bool allowZero)
    {
        var count = reader.ReadInt32();
        if (count < (allowZero ? 0 : 1) || count > maximum)
            throw new InvalidDataException($"An aggregate checkpoint collection count is invalid: {count}.");
        return count;
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length is <= 0 or > MaximumStringLength)
            throw new InvalidDataException("An aggregate checkpoint string has an invalid encoded length.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length is <= 0 or > MaximumStringLength)
            throw new InvalidDataException("An aggregate checkpoint string length is invalid.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException("An aggregate checkpoint string is truncated.");
        return new UTF8Encoding(false, true).GetString(bytes);
    }
}
