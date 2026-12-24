using System.Security.Cryptography;
using ServerApp.Host;

var checks = new (string Name, Action Run)[]
{
    ("registered destination resolves only with matching artifact bytes", ResolvesPinnedArtifact),
    ("unknown destination is rejected", RejectsUnknownDestination),
    ("path traversal registration is rejected", RejectsPathTraversal),
    ("digest mismatch is rejected", RejectsDigestMismatch),
    ("duplicate destination IDs are rejected", RejectsDuplicateIds),
    ("unapproved production registration is rejected", RejectsUnapprovedProduction),
    ("non-full source commit is rejected", RejectsAbbreviatedCommit),
    ("absolute artifact path is rejected", RejectsAbsolutePath),
    ("malformed digest is rejected", RejectsMalformedDigest),
    ("malformed repository identity is rejected", RejectsMalformedRepository),
    ("missing schema identity is rejected", RejectsMissingSchema),
    ("resolved artifact bytes are defensively copied", ReturnsDefensiveArtifactCopy),
    ("artifact resolution rejects bytes above the configured bound", RejectsOversizedArtifact),
    ("artifact limit rejects zero and values above the hard ceiling", RejectsInvalidArtifactLimits),
    ("custom artifact limit permits an exact-boundary payload", AcceptsArtifactAtConfiguredLimit)
};

foreach (var (name, run) in checks)
{
    run();
    Console.WriteLine($"PASS {name}");
}

Console.WriteLine($"PASS all {checks.Length} OpenClaw destination registry contract checks");

static void ResolvesPinnedArtifact()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("{\\"fixture\\":true}");
    var registration = CreateRegistration(bytes);
    var registry = new OpenClawDestinationRegistry([registration]);
    var resolved = registry.Resolve("fixture.destination", bytes);

    Assert(resolved.Registration == registration, "The resolver returned a different registration.");
    Assert(resolved.ArtifactBytes.Span.SequenceEqual(bytes), "The resolver returned different artifact bytes.");
}

static void RejectsUnknownDestination()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registry = new OpenClawDestinationRegistry([CreateRegistration(bytes)]);
    AssertThrows<KeyNotFoundException>(() => registry.Resolve("unknown.destination", bytes));
}

static void RejectsPathTraversal()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { ArtifactPath = "../outside.json" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsDigestMismatch()
{
    var registeredBytes = System.Text.Encoding.UTF8.GetBytes("registered");
    var suppliedBytes = System.Text.Encoding.UTF8.GetBytes("different");
    var registry = new OpenClawDestinationRegistry([CreateRegistration(registeredBytes)]);
    AssertThrows<InvalidDataException>(() => registry.Resolve("fixture.destination", suppliedBytes));
}

static void RejectsDuplicateIds()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes);
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration, registration]));
}

static void RejectsUnapprovedProduction()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with
    {
        Maturity = OpenClawDestinationMaturity.Production,
        OwnerApproved = false
    };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsAbbreviatedCommit()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { SourceCommit = "abc1234" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsAbsolutePath()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { ArtifactPath = "/etc/passwd" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsMalformedDigest()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { Sha256 = "not-a-digest" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsMalformedRepository()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { RepositoryFullName = "owner/repository/extra" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void RejectsMissingSchema()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes) with { SchemaId = "" };
    AssertThrows<ArgumentException>(() => new OpenClawDestinationRegistry([registration]));
}

static void ReturnsDefensiveArtifactCopy()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registry = new OpenClawDestinationRegistry([CreateRegistration(bytes)]);
    var resolved = registry.Resolve("fixture.destination", bytes);
    bytes[0] = (byte)'X';
    Assert(resolved.ArtifactBytes.Span[0] == (byte)'f',
        "The resolved artifact must not share the caller's mutable buffer.");
}

static void RejectsOversizedArtifact()
{
    var registeredBytes = new byte[9];
    var registry = new OpenClawDestinationRegistry(
        [CreateRegistration(registeredBytes)],
        maximumArtifactBytes: 8);

    AssertThrows<InvalidDataException>(() => registry.Resolve("fixture.destination", registeredBytes));
}

static void RejectsInvalidArtifactLimits()
{
    var bytes = System.Text.Encoding.UTF8.GetBytes("fixture");
    var registration = CreateRegistration(bytes);

    AssertThrows<ArgumentOutOfRangeException>(() =>
        new OpenClawDestinationRegistry([registration], maximumArtifactBytes: 0));
    AssertThrows<ArgumentOutOfRangeException>(() =>
        new OpenClawDestinationRegistry(
            [registration],
            maximumArtifactBytes: OpenClawDestinationRegistry.AbsoluteMaximumArtifactBytes + 1));
}

static void AcceptsArtifactAtConfiguredLimit()
{
    var bytes = new byte[8];
    var registry = new OpenClawDestinationRegistry(
        [CreateRegistration(bytes)],
        maximumArtifactBytes: bytes.Length);

    var resolved = registry.Resolve("fixture.destination", bytes);
    Assert(resolved.ArtifactBytes.Length == bytes.Length,
        "An artifact exactly at the configured byte limit should resolve.");
}

static OpenClawDestinationRegistration CreateRegistration(byte[] artifactBytes) =>
    new(
        "fixture.destination",
        "TrentBest/WorkshopFixture",
        "0123456789abcdef0123456789abcdef01234567",
        "fixtures/destination.json",
        Convert.ToHexString(SHA256.HashData(artifactBytes)),
        "workshop.destination",
        "1",
        OpenClawDestinationMaturity.TestOnly,
        OwnerApproved: false);

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertThrows<TException>(Action action) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}
