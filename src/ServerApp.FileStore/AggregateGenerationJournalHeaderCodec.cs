using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ServerApp.FileStore;

/// <summary>
/// File-level identity header for manifested journal generations. The header is immutable;
/// append frames begin immediately after it.
/// </summary>
internal static class AggregateGenerationJournalHeaderCodec
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SWAGH001");
    public const int HeaderLength = 76;
    private const int SchemaVersion = 1;
    private const int ChecksumLength = 32;

    public static byte[] Create(AggregateGenerationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8, 4), SchemaVersion);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(12, 8), manifest.Generation);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(20, 8), manifest.RetentionEpoch);
        manifest.JournalIdentity.ToByteArray().CopyTo(header, 28);
        SHA256.HashData(header.AsSpan(0, HeaderLength - ChecksumLength))
            .CopyTo(header.AsSpan(HeaderLength - ChecksumLength));
        return header;
    }

    public static void Validate(string journalPath, AggregateGenerationManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        ArgumentNullException.ThrowIfNull(manifest);
        using var stream = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < HeaderLength)
            throw new InvalidDataException("The manifested aggregate journal is missing its generation identity header.");

        Span<byte> header = stackalloc byte[HeaderLength];
        stream.ReadExactly(header);
        if (!header[..Magic.Length].SequenceEqual(Magic))
            throw new InvalidDataException("The aggregate generation journal header magic is invalid.");
        var schema = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(8, 4));
        if (schema != SchemaVersion)
            throw new NotSupportedException($"Aggregate generation journal header schema {schema} is not supported.");

        var expectedDigest = SHA256.HashData(header[..(HeaderLength - ChecksumLength)]);
        if (!CryptographicOperations.FixedTimeEquals(
                expectedDigest, header[(HeaderLength - ChecksumLength)..]))
            throw new InvalidDataException("The aggregate generation journal header checksum is invalid.");

        var generation = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(12, 8));
        var retentionEpoch = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(20, 8));
        var identity = new Guid(header.Slice(28, 16));
        if (generation != manifest.Generation ||
            retentionEpoch != manifest.RetentionEpoch ||
            identity != manifest.JournalIdentity)
            throw new InvalidDataException("The aggregate generation journal header does not match the active manifest.");
    }
}
