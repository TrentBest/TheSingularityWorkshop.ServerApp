using System.Security.Cryptography;
using System.Text;
using ServerApp.Core;
using ServerApp.FileStore;

internal static class AggregateCheckpointSetCodecContractChecks
{
    public static Task RunAsync()
    {
        RoundTripsOpaqueSnapshotsAndReceiptIndexes();
        RejectsFileChecksumTampering();
        RejectsReceiptsOutsideCoveredRevision();
        RejectsReceiptEventIdsMissingFromIndex();
        RejectsDuplicateAggregateSnapshots();
        return Task.CompletedTask;
    }

    private static void RoundTripsOpaqueSnapshotsAndReceiptIndexes()
    {
        var key = Key();
        var payload = Encoding.UTF8.GetBytes("domain-owned snapshot at revision two");
        var snapshot = AggregateSnapshotCheckpoint.Create(key, 2, "city.place.snapshot", 3, payload);
        var eventIds = new[] { "event-a", "event-b" };
        var fingerprint = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var receipt = new AggregateCommitReceipt(
            key, "command-a", 1, new string('a', 64),
            Array.AsReadOnly(new[] { "event-a" }), false);
        var entry = new AggregateCheckpointEntry(
            snapshot, eventIds,
            [new AggregateCheckpointReceipt("command-a", fingerprint, receipt)]);
        var encoded = AggregateCheckpointSetCodec.Encode(new AggregateCheckpointSet([entry]));
        var decoded = AggregateCheckpointSetCodec.Decode(encoded);
        var restored = decoded.Entries.Single();

        Require(decoded.Entries.Count == 1 &&
                restored.Snapshot.Key == key &&
                restored.Snapshot.CoveredRevision == 2 &&
                restored.Snapshot.SchemaId == "city.place.snapshot" &&
                restored.Snapshot.SchemaVersion == 3 &&
                restored.Snapshot.CanonicalPayload.Span.SequenceEqual(payload) &&
                restored.EventIds.SequenceEqual(eventIds) &&
                restored.Receipts.Count == 1 &&
                restored.Receipts[0].IdempotencyKey == "command-a" &&
                restored.Receipts[0].Fingerprint.Span.SequenceEqual(fingerprint) &&
                restored.Receipts[0].Receipt.CommittedRevision == 1 &&
                restored.Receipts[0].Receipt.EventIds.SequenceEqual(["event-a"]) &&
                !restored.Receipts[0].Receipt.WasReplayed,
            "The checkpoint set did not preserve opaque snapshot bytes, event identity, and original receipt fingerprints.");
    }

    private static void RejectsFileChecksumTampering()
    {
        var encoded = EncodeValidSet();
        encoded[^1] ^= 0x80;
        AssertThrows<InvalidDataException>(
            () => AggregateCheckpointSetCodec.Decode(encoded),
            "A checkpoint set with a tampered file checksum was accepted.");
    }

    private static void RejectsReceiptsOutsideCoveredRevision()
    {
        var key = Key();
        var snapshot = AggregateSnapshotCheckpoint.Create(
            key, 1, "city.place.snapshot", 1, Encoding.UTF8.GetBytes("snapshot"));
        var receipt = new AggregateCommitReceipt(
            key, "future-command", 2, new string('b', 64),
            Array.AsReadOnly(new[] { "event-future" }), false);
        AssertThrows<InvalidDataException>(
            () => new AggregateCheckpointEntry(snapshot, ["event-future"],
                [new AggregateCheckpointReceipt("future-command", new byte[32], receipt)]),
            "A receipt committed after the snapshot's covered revision was accepted.");
    }

    private static void RejectsReceiptEventIdsMissingFromIndex()
    {
        var key = Key();
        var snapshot = AggregateSnapshotCheckpoint.Create(
            key, 2, "city.place.snapshot", 1, Encoding.UTF8.GetBytes("snapshot"));
        var receipt = new AggregateCommitReceipt(
            key, "command-a", 1, new string('c', 64),
            Array.AsReadOnly(new[] { "event-not-indexed" }), false);
        AssertThrows<InvalidDataException>(
            () => new AggregateCheckpointEntry(snapshot, ["event-indexed"],
                [new AggregateCheckpointReceipt("command-a", new byte[32], receipt)]),
            "A receipt referenced an event ID missing from the checkpoint uniqueness index.");
    }

    private static void RejectsDuplicateAggregateSnapshots()
    {
        var key = Key();
        var first = Entry(key, "event-a", "command-a");
        var second = Entry(key, "event-b", "command-b");
        AssertThrows<InvalidDataException>(
            () => new AggregateCheckpointSet([first, second]),
            "A checkpoint set containing the same aggregate identity twice was accepted.");
    }

    private static byte[] EncodeValidSet()
    {
        var entry = Entry(Key(), "event-a", "command-a");
        return AggregateCheckpointSetCodec.Encode(new AggregateCheckpointSet([entry]));
    }

    private static AggregateCheckpointEntry Entry(AggregateKey key, string eventId, string commandId)
    {
        var snapshot = AggregateSnapshotCheckpoint.Create(
            key, 1, "city.place.snapshot", 1, Encoding.UTF8.GetBytes("snapshot"));
        var receipt = new AggregateCommitReceipt(
            key, commandId, 1, new string('d', 64),
            Array.AsReadOnly(new[] { eventId }), false);
        return new AggregateCheckpointEntry(
            snapshot, [eventId],
            [new AggregateCheckpointReceipt(commandId, new byte[32], receipt)]);
    }

    private static AggregateKey Key() => new("tenant-checkpoint", "city.place", "place-1");

    private static void AssertThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
