using System.Security.Cryptography;

namespace ServerApp.Host;

/// <summary>
/// Maturity is an explicit property of a host-owned destination registration.
/// TestOnly registrations may use deterministic fixtures; they are never production discovery.
/// </summary>
public enum OpenClawDestinationMaturity
{
    TestOnly,
    Preview,
    Production
}

/// <summary>
/// Immutable source identity for one capability-discovery destination.
/// The request supplies only DestinationId; every other value is host-owned.
/// </summary>
public sealed record OpenClawDestinationRegistration(
    string DestinationId,
    string RepositoryFullName,
    string SourceCommit,
    string ArtifactPath,
    string Sha256,
    string SchemaId,
    string SchemaVersion,
    OpenClawDestinationMaturity Maturity,
    bool OwnerApproved)
{
    internal void Validate()
    {
        if (!IsToken(DestinationId, allowDot: true))
            throw new ArgumentException("Destination ID must be a normalized lowercase token.", nameof(DestinationId));

        var repositoryParts = RepositoryFullName?.Split('/');
        if (repositoryParts is not { Length: 2 } ||
            repositoryParts.Any(part => !IsRepositoryPart(part)))
            throw new ArgumentException("Repository identity must be exactly owner/repository.", nameof(RepositoryFullName));

        if (SourceCommit is null || SourceCommit.Length != 40 || !IsHex(SourceCommit))
            throw new ArgumentException("Source commit must be a full 40-character Git object ID.", nameof(SourceCommit));

        if (!IsSafeRepositoryPath(ArtifactPath))
            throw new ArgumentException("Artifact path must be a safe repository-relative path using forward slashes.", nameof(ArtifactPath));

        if (Sha256 is null || Sha256.Length != 64 || !IsHex(Sha256))
            throw new ArgumentException("Artifact digest must be a 64-character SHA-256 hex value.", nameof(Sha256));

        if (!IsBoundedToken(SchemaId, 128) || !IsBoundedToken(SchemaVersion, 64))
            throw new ArgumentException("Schema identity and version must be bounded non-empty tokens.");

        if (!Enum.IsDefined(Maturity))
            throw new ArgumentOutOfRangeException(nameof(Maturity));

        if (Maturity != OpenClawDestinationMaturity.TestOnly && !OwnerApproved)
            throw new ArgumentException("Preview and production registrations require explicit owner approval.", nameof(OwnerApproved));
    }

    private static bool IsToken(string? value, bool allowDot)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128 || value != value.ToLowerInvariant())
            return false;

        return value.All(character =>
            character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' ||
            (allowDot && character == '.'));
    }

    private static bool IsRepositoryPart(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value is not "." and not ".." &&
        value.All(character =>
            character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');

    private static bool IsSafeRepositoryPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 ||
            value.StartsWith('/') || value.Contains('\\') || value.Contains(':') ||
            value.Any(char.IsControl))
            return false;

        var segments = value.Split('/');
        return segments.All(segment =>
            segment.Length > 0 &&
            segment is not "." and not ".." &&
            segment.All(character =>
                character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.'));
    }

    private static bool IsBoundedToken(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maximumLength &&
        !value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));

    private static bool IsHex(string value) =>
        value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
}

/// <summary>
/// A resolved artifact is returned only after its bytes match the immutable registration digest.
/// The returned byte memory is a defensive copy of the supplied artifact.
/// </summary>
public sealed record ResolvedOpenClawDestination(
    OpenClawDestinationRegistration Registration,
    ReadOnlyMemory<byte> ArtifactBytes);

/// <summary>
/// In-memory, immutable registry/resolver. It has no network, filesystem, or persistence behavior.
/// Production registrations must be supplied by trusted host configuration.
/// Artifact hashing and defensive copying are bounded by the configured maximum byte count.
/// </summary>
public sealed class OpenClawDestinationRegistry
{
    public const int DefaultMaximumArtifactBytes = 1_048_576;
    public const int AbsoluteMaximumArtifactBytes = 16_777_216;

    private readonly IReadOnlyDictionary<string, OpenClawDestinationRegistration> _registrations;
    private readonly int _maximumArtifactBytes;

    public OpenClawDestinationRegistry(
        IEnumerable<OpenClawDestinationRegistration> registrations,
        int maximumArtifactBytes = DefaultMaximumArtifactBytes)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        if (maximumArtifactBytes is < 1 or > AbsoluteMaximumArtifactBytes)
            throw new ArgumentOutOfRangeException(
                nameof(maximumArtifactBytes),
                $"The artifact byte limit must be between 1 and {AbsoluteMaximumArtifactBytes}.");

        _maximumArtifactBytes = maximumArtifactBytes;
        var snapshot = new Dictionary<string, OpenClawDestinationRegistration>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            registration.Validate();

            if (!snapshot.TryAdd(registration.DestinationId, registration))
                throw new ArgumentException(
                    $"Duplicate destination registration '{registration.DestinationId}'.",
                    nameof(registrations));
        }

        _registrations = new System.Collections.ObjectModel.ReadOnlyDictionary<string, OpenClawDestinationRegistration>(snapshot);
    }

    public ResolvedOpenClawDestination Resolve(string destinationId, ReadOnlySpan<byte> artifactBytes)
    {
        if (string.IsNullOrWhiteSpace(destinationId))
            throw new ArgumentException("A destination ID is required.", nameof(destinationId));

        if (!_registrations.TryGetValue(destinationId, out var registration))
            throw new KeyNotFoundException($"Destination '{destinationId}' is not registered.");

        if (artifactBytes.Length > _maximumArtifactBytes)
            throw new InvalidDataException(
                $"Destination artifact exceeds the configured {_maximumArtifactBytes}-byte limit.");

        var expectedDigest = Convert.FromHexString(registration.Sha256);
        var actualDigest = SHA256.HashData(artifactBytes);
        if (!CryptographicOperations.FixedTimeEquals(expectedDigest, actualDigest))
            throw new InvalidDataException("Destination artifact bytes do not match the registered SHA-256 digest.");

        return new ResolvedOpenClawDestination(registration, artifactBytes.ToArray());
    }
}
