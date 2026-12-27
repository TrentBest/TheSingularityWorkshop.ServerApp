using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ServerApp.FileStore;

/// <summary>Validated metadata for one immutable aggregate-store generation.</summary>
internal sealed record AggregateGenerationManifest(
    long Generation,
    long RetentionEpoch,
    Guid JournalIdentity,
    string JournalFileName,
    string? CheckpointFileName,
    string? CheckpointSchemaId,
    int? CheckpointSchemaVersion,
    long? CheckpointRevision,
    byte[]? CheckpointSha256);

/// <summary>Resolved active generation paths. Generation zero is the pre-manifest journal layout.</summary>
internal sealed record AggregateGenerationDescriptor(
    long Generation,
    long RetentionEpoch,
    Guid JournalIdentity,
    string JournalPath,
    string? CheckpointPath,
    bool IsLegacy,
    string? CheckpointSchemaId = null,
    int? CheckpointSchemaVersion = null,
    long? CheckpointRevision = null);

/// <summary>
/// Strict, checksummed active-manifest codec. It validates names and referenced immutable files,
/// but does not yet switch generations or interpret checkpoint payloads.
/// </summary>
internal static class AggregateGenerationManifestCodec
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SWAGM001");
    private const int SchemaVersion = 1;
    private const int ChecksumLength = 32;
    private const int MaximumManifestLength = 16 * 1024;
    private const int MaximumStringLength = 4096;

    public const string ManifestFileName = "aggregate-active.manifest";
    public const string LegacyJournalFileName = "aggregate-events.journal";

    public static byte[] Encode(AggregateGenerationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ValidateStructure(manifest);

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(SchemaVersion);
            writer.Write(manifest.Generation);
            writer.Write(manifest.RetentionEpoch);
            writer.Write(manifest.JournalIdentity.ToByteArray());
            WriteString(writer, manifest.JournalFileName);
            writer.Write(manifest.CheckpointFileName is not null);
            if (manifest.CheckpointFileName is not null)
            {
                WriteString(writer, manifest.CheckpointFileName);
                WriteString(writer, manifest.CheckpointSchemaId!);
                writer.Write(manifest.CheckpointSchemaVersion!.Value);
                writer.Write(manifest.CheckpointRevision!.Value);
                writer.Write(manifest.CheckpointSha256!);
            }
        }

        var body = stream.ToArray();
        if (body.Length + ChecksumLength > MaximumManifestLength)
            throw new InvalidDataException("The aggregate generation manifest exceeds its configured size limit.");
        var encoded = new byte[body.Length + ChecksumLength];
        body.CopyTo(encoded, 0);
        SHA256.HashData(body).CopyTo(encoded, body.Length);
        return encoded;
    }

    public static AggregateGenerationManifest Decode(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length < Magic.Length + sizeof(int) + (2 * sizeof(long)) + 16 + sizeof(int) + ChecksumLength ||
            encoded.Length > MaximumManifestLength)
            throw new InvalidDataException("The aggregate generation manifest has an invalid length.");

        var body = encoded[..^ChecksumLength];
        var expected = SHA256.HashData(body);
        if (!CryptographicOperations.FixedTimeEquals(expected, encoded[^ChecksumLength..]))
            throw new InvalidDataException("The aggregate generation manifest checksum is invalid.");

        using var stream = new MemoryStream(body.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, new UTF8Encoding(false, true), leaveOpen: false);
        if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
            throw new InvalidDataException("The aggregate generation manifest magic is invalid.");
        var schema = reader.ReadInt32();
        if (schema != SchemaVersion)
            throw new NotSupportedException($"Aggregate generation manifest schema {schema} is not supported.");

        var generation = reader.ReadInt64();
        var retentionEpoch = reader.ReadInt64();
        var journalIdentityBytes = reader.ReadBytes(16);
        if (journalIdentityBytes.Length != 16)
            throw new EndOfStreamException("The aggregate journal identity is truncated.");
        var journalIdentity = new Guid(journalIdentityBytes);
        var journalFileName = ReadString(reader);

        string? checkpointFileName = null;
        string? checkpointSchemaId = null;
        int? checkpointSchemaVersion = null;
        long? checkpointRevision = null;
        byte[]? checkpointSha256 = null;
        if (reader.ReadBoolean())
        {
            checkpointFileName = ReadString(reader);
            checkpointSchemaId = ReadString(reader);
            checkpointSchemaVersion = reader.ReadInt32();
            checkpointRevision = reader.ReadInt64();
            checkpointSha256 = reader.ReadBytes(ChecksumLength);
            if (checkpointSha256.Length != ChecksumLength)
                throw new EndOfStreamException("The aggregate checkpoint digest is truncated.");
        }

        if (stream.Position != stream.Length)
            throw new InvalidDataException("The aggregate generation manifest contains trailing bytes.");

        var manifest = new AggregateGenerationManifest(
            generation, retentionEpoch, journalIdentity, journalFileName,
            checkpointFileName, checkpointSchemaId, checkpointSchemaVersion,
            checkpointRevision, checkpointSha256);
        ValidateStructure(manifest);
        return manifest;
    }

    public static AggregateGenerationDescriptor ResolveActive(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var directory = Path.GetFullPath(directoryPath);
        var manifestPath = Path.Combine(directory, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return new AggregateGenerationDescriptor(
                0, 1, Guid.Empty,
                Path.Combine(directory, LegacyJournalFileName),
                null, true);
        }

        var bytes = File.ReadAllBytes(manifestPath);
        return ResolveManifest(directory, Decode(bytes));
    }

    public static AggregateGenerationDescriptor ResolveCandidate(
        string directoryPath,
        AggregateGenerationManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(manifest);
        return ResolveManifest(Path.GetFullPath(directoryPath), manifest);
    }

    private static AggregateGenerationDescriptor ResolveManifest(
        string directory,
        AggregateGenerationManifest manifest)
    {
        ValidateStructure(manifest);
        var journalPath = Path.Combine(directory, manifest.JournalFileName);
        if (!File.Exists(journalPath))
            throw new InvalidDataException("The active aggregate generation references a missing journal file.");
        AggregateGenerationJournalHeaderCodec.Validate(journalPath, manifest);
        if (new FileInfo(journalPath).Length > 512L * 1024 * 1024)
            throw new InvalidDataException("The active aggregate generation journal exceeds the configured recovery limit.");

        string? checkpointPath = null;
        if (manifest.CheckpointFileName is not null)
        {
            checkpointPath = Path.Combine(directory, manifest.CheckpointFileName);
            if (!File.Exists(checkpointPath))
                throw new InvalidDataException("The active aggregate generation references a missing checkpoint file.");
            var checkpointInfo = new FileInfo(checkpointPath);
            if (checkpointInfo.Length > AggregateCheckpointFileMaximumLength)
                throw new InvalidDataException("The active aggregate checkpoint exceeds the configured recovery limit.");
            var actualDigest = SHA256.HashData(File.ReadAllBytes(checkpointPath));
            if (!CryptographicOperations.FixedTimeEquals(actualDigest, manifest.CheckpointSha256!))
                throw new InvalidDataException("The active aggregate checkpoint file checksum is invalid.");
        }

        return new AggregateGenerationDescriptor(
            manifest.Generation, manifest.RetentionEpoch, manifest.JournalIdentity,
            journalPath, checkpointPath, false,
            manifest.CheckpointSchemaId, manifest.CheckpointSchemaVersion, manifest.CheckpointRevision);
    }

    private const long AggregateCheckpointFileMaximumLength = 512L * 1024 * 1024;

    private static void ValidateStructure(AggregateGenerationManifest manifest)
    {
        if (manifest.Generation <= 0)
            throw new InvalidDataException("A manifested aggregate generation number must be positive.");
        if (manifest.RetentionEpoch <= 0)
            throw new InvalidDataException("An aggregate retention epoch must be positive.");
        if (manifest.JournalIdentity == Guid.Empty)
            throw new InvalidDataException("An aggregate generation journal identity cannot be empty.");

        var expectedJournal = $"aggregate-events-g{manifest.Generation:D20}-{manifest.JournalIdentity:N}.journal";
        if (!string.Equals(manifest.JournalFileName, expectedJournal, StringComparison.Ordinal))
            throw new InvalidDataException("The aggregate generation journal filename does not match its generation identity.");

        var hasCheckpoint = manifest.CheckpointFileName is not null;
        if (!hasCheckpoint)
        {
            if (manifest.CheckpointSchemaId is not null ||
                manifest.CheckpointSchemaVersion is not null ||
                manifest.CheckpointRevision is not null ||
                manifest.CheckpointSha256 is not null)
                throw new InvalidDataException("Checkpoint metadata must be wholly present or wholly absent.");
            return;
        }

        var expectedCheckpoint = $"aggregate-checkpoint-g{manifest.Generation:D20}-{manifest.JournalIdentity:N}.bin";
        if (!string.Equals(manifest.CheckpointFileName, expectedCheckpoint, StringComparison.Ordinal))
            throw new InvalidDataException("The aggregate checkpoint filename does not match its generation identity.");
        if (string.IsNullOrWhiteSpace(manifest.CheckpointSchemaId) ||
            manifest.CheckpointSchemaId.Length > 512 ||
            manifest.CheckpointSchemaId.Any(char.IsControl))
            throw new InvalidDataException("The aggregate checkpoint schema identity is invalid.");
        if (manifest.CheckpointSchemaVersion is null or <= 0 ||
            manifest.CheckpointRevision is null or <= 0)
            throw new InvalidDataException("The aggregate checkpoint schema version and covered revision must be positive.");
        if (manifest.CheckpointSha256 is null || manifest.CheckpointSha256.Length != ChecksumLength)
            throw new InvalidDataException("The aggregate checkpoint digest must be a SHA-256 value.");
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length is <= 0 or > MaximumStringLength)
            throw new InvalidDataException("An aggregate generation manifest string has an invalid length.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length is <= 0 or > MaximumStringLength)
            throw new InvalidDataException("An aggregate generation manifest string length is invalid.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException("An aggregate generation manifest string is truncated.");
        return new UTF8Encoding(false, true).GetString(bytes);
    }
}
