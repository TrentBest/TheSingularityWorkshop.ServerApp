using System.Security.Cryptography;
using ServerApp.Core;
using ServerApp.FileStore;

internal static class AggregateGenerationManifestContractChecks
{
    public static Task RunAsync()
    {
        LegacyJournalResolvesAsGenerationZero();
        ManifestRoundTripsAndResolvesImmutableGeneration();
        RejectsManifestTampering();
        RejectsPathSubstitutionAndTraversal();
        RejectsMissingJournalAndCheckpointCorruption();
        RejectsJournalIdentityMismatch();
        return Task.CompletedTask;
    }

    private static void LegacyJournalResolvesAsGenerationZero()
    {
        using var directory = new TemporaryDirectory();
        var journal = Path.Combine(directory.Path, AggregateGenerationManifestCodec.LegacyJournalFileName);
        File.WriteAllBytes(journal, []);
        var active = AggregateGenerationManifestCodec.ResolveActive(directory.Path);
        Require(active.IsLegacy && active.Generation == 0 && active.RetentionEpoch == 1 &&
                active.JournalIdentity == Guid.Empty &&
                active.JournalPath == journal && active.CheckpointPath is null,
            "A pre-manifest append-only journal did not resolve as generation zero.");
    }

    private static void ManifestRoundTripsAndResolvesImmutableGeneration()
    {
        using var directory = new TemporaryDirectory();
        var identity = Guid.NewGuid();
        var generation = 1L;
        var journalName = JournalName(generation, identity);
        var journalPath = Path.Combine(directory.Path, journalName);
        var manifest = new AggregateGenerationManifest(
            generation, 2, identity, journalName, null, null, null, null, null);
        File.WriteAllBytes(journalPath, AggregateGenerationJournalHeaderCodec.Create(manifest));

        var encoded = AggregateGenerationManifestCodec.Encode(manifest);
        var decoded = AggregateGenerationManifestCodec.Decode(encoded);
        var activePath = Path.Combine(directory.Path, AggregateGenerationManifestCodec.ManifestFileName);
        File.WriteAllBytes(activePath, encoded);
        var active = AggregateGenerationManifestCodec.ResolveActive(directory.Path);

        Require(decoded == manifest &&
                !active.IsLegacy && active.Generation == 1 && active.RetentionEpoch == 2 &&
                active.JournalIdentity == identity && active.JournalPath == journalPath &&
                active.CheckpointPath is null,
            "The generation manifest did not round-trip or resolve its immutable journal reference.");
    }

    private static void RejectsManifestTampering()
    {
        using var directory = new TemporaryDirectory();
        var identity = Guid.NewGuid();
        var manifest = Manifest(1, identity);
        var bytes = AggregateGenerationManifestCodec.Encode(manifest);
        bytes[12] ^= 0x01;
        AssertThrows<InvalidDataException>(
            () => AggregateGenerationManifestCodec.Decode(bytes),
            "A modified active manifest passed checksum validation.");
    }

    private static void RejectsPathSubstitutionAndTraversal()
    {
        var identity = Guid.NewGuid();
        var traversal = Manifest(1, identity) with
        {
            JournalFileName = "../aggregate-events.journal"
        };
        AssertThrows<InvalidDataException>(
            () => AggregateGenerationManifestCodec.Encode(traversal),
            "A generation manifest accepted a traversal path.");

        var substituted = Manifest(1, identity) with
        {
            JournalFileName = JournalName(2, identity)
        };
        AssertThrows<InvalidDataException>(
            () => AggregateGenerationManifestCodec.Encode(substituted),
            "A journal filename not bound to its generation identity was accepted.");
    }

    private static void RejectsMissingJournalAndCheckpointCorruption()
    {
        using (var missingJournalDirectory = new TemporaryDirectory())
        {
            var identity = Guid.NewGuid();
            var manifest = Manifest(1, identity);
            File.WriteAllBytes(
                Path.Combine(missingJournalDirectory.Path, AggregateGenerationManifestCodec.ManifestFileName),
                AggregateGenerationManifestCodec.Encode(manifest));
            AssertThrows<InvalidDataException>(
                () => AggregateGenerationManifestCodec.ResolveActive(missingJournalDirectory.Path),
                "An active manifest referencing a missing journal was accepted.");
        }

        using (var checkpointDirectory = new TemporaryDirectory())
        {
            var identity = Guid.NewGuid();
            var journalName = JournalName(1, identity);
            var manifestWithoutCheckpoint = new AggregateGenerationManifest(
                1, 2, identity, journalName, null, null, null, null, null);
            File.WriteAllBytes(Path.Combine(checkpointDirectory.Path, journalName),
                AggregateGenerationJournalHeaderCodec.Create(manifestWithoutCheckpoint));
            var checkpointName = CheckpointName(1, identity);
            var checkpointBytes = System.Text.Encoding.UTF8.GetBytes("opaque snapshot payload");
            File.WriteAllBytes(Path.Combine(checkpointDirectory.Path, checkpointName), checkpointBytes);
            var manifest = new AggregateGenerationManifest(
                1, 2, identity, journalName, checkpointName,
                "domain.snapshot.v1", 1, 1, SHA256.HashData(checkpointBytes));
            File.WriteAllBytes(
                Path.Combine(checkpointDirectory.Path, AggregateGenerationManifestCodec.ManifestFileName),
                AggregateGenerationManifestCodec.Encode(manifest));

            var resolved = AggregateGenerationManifestCodec.ResolveActive(checkpointDirectory.Path);
            Require(resolved.CheckpointPath == Path.Combine(checkpointDirectory.Path, checkpointName),
                "A valid checkpoint file was not resolved.");

            File.WriteAllText(resolved.CheckpointPath!, "tampered");
            AssertThrows<InvalidDataException>(
                () => AggregateGenerationManifestCodec.ResolveActive(checkpointDirectory.Path),
                "A checkpoint file whose bytes differ from the manifest digest was accepted.");
        }
    }

    private static AggregateGenerationManifest Manifest(long generation, Guid identity) =>
        new(generation, 1, identity, JournalName(generation, identity), null, null, null, null, null);

    private static string JournalName(long generation, Guid identity) =>
        $"aggregate-events-g{generation:D20}-{identity:N}.journal";

    private static string CheckpointName(long generation, Guid identity) =>
        $"aggregate-checkpoint-g{generation:D20}-{identity:N}.bin";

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

    private static void RejectsJournalIdentityMismatch()
    {
        using var directory = new TemporaryDirectory();
        var identity = Guid.NewGuid();
        var manifest = Manifest(1, identity);
        var header = AggregateGenerationJournalHeaderCodec.Create(manifest);
        header[28] ^= 0x01;
        System.Security.Cryptography.SHA256.HashData(header.AsSpan(0, 44))
            .CopyTo(header.AsSpan(44, 32));
        File.WriteAllBytes(Path.Combine(directory.Path, manifest.JournalFileName), header);
        File.WriteAllBytes(
            Path.Combine(directory.Path, AggregateGenerationManifestCodec.ManifestFileName),
            AggregateGenerationManifestCodec.Encode(manifest));

        AssertThrows<InvalidDataException>(
            () => AggregateGenerationManifestCodec.ResolveActive(directory.Path),
            "A journal header with a different generation identity was accepted.");
    }

}
