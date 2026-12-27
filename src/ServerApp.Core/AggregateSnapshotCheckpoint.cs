using System.Security.Cryptography;

namespace ServerApp.Core;

/// <summary>
/// Domain-produced, opaque aggregate checkpoint. The store validates its aggregate identity,
/// covered revision, schema envelope, and SHA-256 checksum without interpreting payload bytes.
/// </summary>
public sealed class AggregateSnapshotCheckpoint
{
    public const int Sha256Length = 32;
    public const int MaximumPayloadLength = 64 * 1024 * 1024;

    private readonly byte[] _canonicalPayload;
    private readonly byte[] _checksum;

    public AggregateSnapshotCheckpoint(
        AggregateKey key,
        long coveredRevision,
        string schemaId,
        int schemaVersion,
        ReadOnlySpan<byte> canonicalPayload,
        ReadOnlySpan<byte> checksum)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        if (coveredRevision <= 0)
            throw new ArgumentOutOfRangeException(nameof(coveredRevision), "A compactable checkpoint must cover a committed revision.");
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaId);
        if (schemaId.Length > 512 || schemaId.Any(char.IsControl))
            throw new ArgumentException("Snapshot schema identity must be at most 512 characters and contain no control characters.", nameof(schemaId));
        if (schemaVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(schemaVersion));
        if (canonicalPayload.Length > MaximumPayloadLength)
            throw new ArgumentOutOfRangeException(nameof(canonicalPayload), $"Snapshot payloads cannot exceed {MaximumPayloadLength} bytes.");
        if (checksum.Length != Sha256Length)
            throw new ArgumentException($"A SHA-256 checksum must contain exactly {Sha256Length} bytes.", nameof(checksum));

        CoveredRevision = coveredRevision;
        SchemaId = schemaId;
        SchemaVersion = schemaVersion;
        _canonicalPayload = canonicalPayload.ToArray();
        _checksum = checksum.ToArray();
    }

    public AggregateKey Key { get; }
    public long CoveredRevision { get; }
    public string SchemaId { get; }
    public int SchemaVersion { get; }

    /// <summary>Returns a defensive copy; callers cannot mutate the checkpoint's canonical bytes.</summary>
    public ReadOnlyMemory<byte> CanonicalPayload => _canonicalPayload.ToArray();

    /// <summary>Returns a defensive copy of the supplied SHA-256 digest.</summary>
    public ReadOnlyMemory<byte> Checksum => _checksum.ToArray();

    /// <summary>Creates a checkpoint envelope and computes its checksum over the exact payload bytes.</summary>
    public static AggregateSnapshotCheckpoint Create(
        AggregateKey key,
        long coveredRevision,
        string schemaId,
        int schemaVersion,
        ReadOnlySpan<byte> canonicalPayload)
    {
        var checksum = SHA256.HashData(canonicalPayload);
        return new AggregateSnapshotCheckpoint(
            key, coveredRevision, schemaId, schemaVersion, canonicalPayload, checksum);
    }

    /// <summary>
    /// Validates the checkpoint against the aggregate whose history it may replace.
    /// This validates framing only; the domain projector remains responsible for payload meaning.
    /// </summary>
    public void ValidateFor(AggregateKey expectedKey, long currentAggregateRevision)
    {
        ArgumentNullException.ThrowIfNull(expectedKey);
        if (currentAggregateRevision < 0)
            throw new ArgumentOutOfRangeException(nameof(currentAggregateRevision));
        if (Key != expectedKey)
            throw new InvalidDataException("The aggregate checkpoint identity does not match the target aggregate.");
        if (CoveredRevision > currentAggregateRevision)
            throw new InvalidDataException("The aggregate checkpoint covers a revision that has not been committed.");
        var actual = SHA256.HashData(_canonicalPayload);
        if (!CryptographicOperations.FixedTimeEquals(actual, _checksum))
            throw new InvalidDataException("The aggregate checkpoint payload checksum is invalid.");
    }
}
