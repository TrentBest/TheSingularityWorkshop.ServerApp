using ServerApp.CiAi;

public static class ServerAppCiAiNoticeVerificationRecordBinaryCodecContractChecks
{
    public static Task RoundTripsCanonicalRecordsAndRejectsMalformedBytes()
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 30, 0, TimeSpan.Zero);
        var record = new ServerAppCiAiNoticeVerificationRecord(
            "receipt-α", new string('a', 64), ServerAppCiAiNoticeVerificationState.Verified,
            2, now, now.AddSeconds(3), "admission-1", null);

        var bytes = ServerAppCiAiNoticeVerificationRecordBinaryCodec.Encode(record);
        Assert(bytes.Length <= 4096, "Encoded record exceeded the format bound.");
        Assert(bytes.AsSpan(0, 4).SequenceEqual("SVCV"u8), "Encoded record magic is not canonical.");
        Assert(ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(bytes) == record,
            "Binary round trip changed semantic record values.");
        Assert(bytes.SequenceEqual(ServerAppCiAiNoticeVerificationRecordBinaryCodec.Encode(record)),
            "Equivalent records did not produce deterministic bytes.");

        AssertThrows<InvalidDataException>(
            () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(ReadOnlySpan<byte>.Empty),
            "An empty binary record was not rejected.");
        for (var length = 1; length < bytes.Length; length++)
            AssertThrows<EndOfStreamException>(
                () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(bytes.AsSpan(0, length)),
                "Truncated binary record was not rejected.");

        var wrongVersion = bytes.ToArray();
        wrongVersion[4] = 99;
        AssertThrows<InvalidDataException>(
            () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(wrongVersion),
            "Unknown format version was not rejected.");

        var trailing = bytes.Concat(new byte[] { 0 }).ToArray();
        AssertThrows<InvalidDataException>(
            () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(trailing),
            "Trailing bytes were not rejected.");

        AssertThrows<InvalidDataException>(
            () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Decode(new byte[4097]),
            "Oversized binary record was not rejected.");

        var invalid = record with { State = (ServerAppCiAiNoticeVerificationState)255 };
        AssertThrows<InvalidDataException>(
            () => ServerAppCiAiNoticeVerificationRecordBinaryCodec.Encode(invalid),
            "Undefined state was not rejected before encoding.");

        return Task.CompletedTask;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }
}
