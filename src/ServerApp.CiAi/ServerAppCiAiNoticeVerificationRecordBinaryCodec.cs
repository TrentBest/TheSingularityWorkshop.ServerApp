using System.Buffers.Binary;
using System.Text;
using TheSingularityWorkshop.FSM_Serialization;

namespace ServerApp.CiAi;

/// <summary>
/// Canonical, bounded binary representation for one notice-verification journal record.
/// The record owns its field meanings; FSM_Serialization supplies the byte-stream boundary.
/// This codec does not own persistence, locking, or journal transition policy.
/// </summary>
public static class ServerAppCiAiNoticeVerificationRecordBinaryCodec
{
    private static ReadOnlySpan<byte> Magic => "SVCV"u8;
    private const byte FormatVersion = 1;
    private const int MaximumRecordBytes = 4096;
    private const int MaximumReceiptIdBytes = 256;
    private const int MaximumAdmissionIdBytes = 256;
    private const int MaximumFailureBytes = 1000;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] Encode(ServerAppCiAiNoticeVerificationRecord record)
    {
        Validate(record);
        using var stream = new MemoryBinaryStream();
        stream.Write(Magic);
        WriteByte(stream, FormatVersion);
        WriteByte(stream, checked((byte)record.State));
        WriteInt32(stream, record.AttemptCount);
        WriteInt64(stream, record.CreatedAt.UtcDateTime.Ticks);
        WriteInt64(stream, record.UpdatedAt.UtcDateTime.Ticks);
        WriteString(stream, record.ReceiptId, MaximumReceiptIdBytes, allowNull: false);
        WriteString(stream, record.PayloadSha256, 64, allowNull: false);
        WriteString(stream, record.AdmissionId, MaximumAdmissionIdBytes, allowNull: true);
        WriteString(stream, record.LastFailure, MaximumFailureBytes, allowNull: true);
        var bytes = stream.ToArray();
        if (bytes.Length > MaximumRecordBytes)
            throw new InvalidDataException("Notice verification record exceeds the binary format limit.");
        return bytes;
    }

    public static ServerAppCiAiNoticeVerificationRecord Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Length > MaximumRecordBytes)
            throw new InvalidDataException("Notice verification record length is outside the permitted range.");

        using var stream = new MemoryBinaryStream(bytes.ToArray());
        Span<byte> magic = stackalloc byte[4];
        stream.ReadExactly(magic);
        if (!magic.SequenceEqual(Magic))
            throw new InvalidDataException("Notice verification record magic is invalid.");

        var version = ReadByte(stream);
        if (version != FormatVersion)
            throw new InvalidDataException($"Unsupported notice verification record format version: {version}.");

        var stateValue = ReadByte(stream);
        if (!Enum.IsDefined(typeof(ServerAppCiAiNoticeVerificationState), (int)stateValue))
            throw new InvalidDataException("Notice verification record state is invalid.");

        var attempts = ReadInt32(stream);
        var createdTicks = ReadInt64(stream);
        var updatedTicks = ReadInt64(stream);
        var receiptId = ReadString(stream, MaximumReceiptIdBytes, allowNull: false)!;
        var digest = ReadString(stream, 64, allowNull: false)!;
        var admissionId = ReadString(stream, MaximumAdmissionIdBytes, allowNull: true);
        var failure = ReadString(stream, MaximumFailureBytes, allowNull: true);

        if (stream.Position != stream.Length)
            throw new InvalidDataException("Notice verification record contains trailing bytes.");

        DateTimeOffset createdAt;
        DateTimeOffset updatedAt;
        try
        {
            createdAt = new DateTimeOffset(createdTicks, TimeSpan.Zero);
            updatedAt = new DateTimeOffset(updatedTicks, TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException("Notice verification record timestamp is invalid.", exception);
        }

        var record = new ServerAppCiAiNoticeVerificationRecord(
            receiptId, digest, (ServerAppCiAiNoticeVerificationState)stateValue,
            attempts, createdAt, updatedAt, admissionId, failure);
        Validate(record);
        return record;
    }

    private static void Validate(ServerAppCiAiNoticeVerificationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.ReceiptId) ||
            StrictUtf8.GetByteCount(record.ReceiptId) is 0 or > MaximumReceiptIdBytes)
            throw new InvalidDataException("Receipt identity is empty or exceeds its binary field limit.");
        if (string.IsNullOrEmpty(record.PayloadSha256) || record.PayloadSha256.Length != 64 ||
            !record.PayloadSha256.All(Uri.IsHexDigit) ||
            record.PayloadSha256 != record.PayloadSha256.ToLowerInvariant())
            throw new InvalidDataException("Payload digest must be a lowercase SHA-256 value.");
        if (record.AttemptCount < 0 || record.CreatedAt == default ||
            record.UpdatedAt < record.CreatedAt || !Enum.IsDefined(record.State))
            throw new InvalidDataException("Notice verification record metadata is invalid.");
        if (record.State == ServerAppCiAiNoticeVerificationState.Verified &&
            string.IsNullOrWhiteSpace(record.AdmissionId))
            throw new InvalidDataException("Verified record must identify its evidence admission.");
        if (record.State != ServerAppCiAiNoticeVerificationState.Verified && record.AdmissionId is not null)
            throw new InvalidDataException("Only verified records may carry an evidence admission identity.");
        ValidateOptionalString(record.AdmissionId, MaximumAdmissionIdBytes, "Admission identity");
        ValidateOptionalString(record.LastFailure, MaximumFailureBytes, "Failure detail");
    }

    private static void ValidateOptionalString(string? value, int maximumBytes, string field)
    {
        if (value is not null && (value.Length == 0 || StrictUtf8.GetByteCount(value) > maximumBytes))
            throw new InvalidDataException($"{field} is empty or exceeds its binary field limit.");
    }

    private static void WriteByte(IBinaryStream stream, byte value)
    {
        Span<byte> buffer = stackalloc byte[1];
        buffer[0] = value;
        stream.Write(buffer);
    }

    private static byte ReadByte(IBinaryStream stream)
    {
        Span<byte> buffer = stackalloc byte[1];
        stream.ReadExactly(buffer);
        return buffer[0];
    }

    private static void WriteInt32(IBinaryStream stream, int value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static int ReadInt32(IBinaryStream stream)
    {
        Span<byte> buffer = stackalloc byte[sizeof(int)];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    private static void WriteInt64(IBinaryStream stream, long value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static long ReadInt64(IBinaryStream stream)
    {
        Span<byte> buffer = stackalloc byte[sizeof(long)];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }

    private static void WriteString(IBinaryStream stream, string? value, int maximumBytes, bool allowNull)
    {
        if (value is null)
        {
            if (!allowNull)
                throw new InvalidDataException("A required binary string is null.");
            WriteUInt16(stream, ushort.MaxValue);
            return;
        }

        var byteCount = StrictUtf8.GetByteCount(value);
        if (byteCount == 0 || byteCount > maximumBytes || byteCount >= ushort.MaxValue)
            throw new InvalidDataException("Binary string is empty or exceeds its field limit.");
        var bytes = StrictUtf8.GetBytes(value);
        WriteUInt16(stream, checked((ushort)bytes.Length));
        stream.Write(bytes);
    }

    private static string? ReadString(IBinaryStream stream, int maximumBytes, bool allowNull)
    {
        var length = ReadUInt16(stream);
        if (length == ushort.MaxValue)
        {
            if (!allowNull)
                throw new InvalidDataException("A required binary string is null.");
            return null;
        }
        if (length == 0 || length > maximumBytes)
            throw new InvalidDataException("Binary string length is outside the permitted range.");

        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("Binary string is not valid UTF-8.", exception);
        }
    }

    private static void WriteUInt16(IBinaryStream stream, ushort value)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        stream.Write(buffer);
    }

    private static ushort ReadUInt16(IBinaryStream stream)
    {
        Span<byte> buffer = stackalloc byte[sizeof(ushort)];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadUInt16LittleEndian(buffer);
    }
}
