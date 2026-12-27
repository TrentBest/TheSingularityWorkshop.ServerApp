using System.Text.Json;
using TheSingularityWorkshop.Physics.Mechanics;

namespace ServerApp.Railway;

/// <summary>
/// Versioned, immutable seed for reconstructing one authoritative railway session.
/// This is host-owned state; it is never accepted from a browser command.
/// </summary>
public sealed record RailwaySessionStart(
    int SchemaVersion,
    string SessionId,
    ServerApp.Core.RailwayScenarioIdentity Scenario,
    string PhysicsSourceRevision,
    HoElectricTrainStepper.LocomotiveDefinition Locomotive,
    HoElectricTrainStepper.CarDefinition[] ConsistCars,
    HoElectricTrainStepper.TrainState InitialState,
    double SupplyVoltageVolts,
    double SupplyCurrentLimitAmperes,
    double GradeRadians,
    double FixedTimeStepSeconds,
    double GravitationalAccelerationMetresPerSecondSquared)
{
    /// <summary>Stable Profiles identity that owns this player session.</summary>
    public Guid OwnerProfileId { get; init; }
    public const int CurrentSchemaVersion = 2;
    public const double DefaultGravity = 9.80665d;

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported railway session seed schema: {SchemaVersion}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(SessionId);
        if (OwnerProfileId == Guid.Empty)
            throw new InvalidDataException("Railway session seed must bind a non-empty owner ProfileId.");
        ArgumentNullException.ThrowIfNull(Scenario);
        ArgumentNullException.ThrowIfNull(Locomotive);
        ArgumentNullException.ThrowIfNull(ConsistCars);
        Scenario.Validate();
        Locomotive.Validate();
        if (!InitialState.IsValid)
            throw new InvalidDataException("Railway session seed contains an invalid initial Physics state.");
        if (!string.Equals(Scenario.LocomotiveId, Locomotive.Id, StringComparison.Ordinal) ||
            !string.Equals(Scenario.ParameterSetId, Locomotive.ParameterSetId, StringComparison.Ordinal))
            throw new InvalidDataException("Railway session seed locomotive/parameter identity does not match its scenario.");
        if (PhysicsSourceRevision.Length != 40 || !PhysicsSourceRevision.All(Uri.IsHexDigit))
            throw new InvalidDataException("Railway session seed must pin a full Physics Git commit SHA.");
        if (ConsistCars.Any(car => car is null))
            throw new InvalidDataException("Railway session seed contains a null consist car.");
        _ = new HoElectricTrainStepper.Consist(ConsistCars);
        if (!double.IsFinite(SupplyVoltageVolts) || SupplyVoltageVolts < 0d ||
            !double.IsFinite(SupplyCurrentLimitAmperes) || SupplyCurrentLimitAmperes < 0d ||
            !double.IsFinite(GradeRadians) || Math.Abs(GradeRadians) > Math.PI / 4d ||
            !double.IsFinite(FixedTimeStepSeconds) || FixedTimeStepSeconds <= 0d || FixedTimeStepSeconds > 0.25d ||
            !double.IsFinite(GravitationalAccelerationMetresPerSecondSquared) ||
            GravitationalAccelerationMetresPerSecondSquared <= 0d)
            throw new InvalidDataException("Railway session seed contains invalid Physics solver inputs.");
    }

    public HoElectricTrainStepper.Consist CreateConsist() => new(ConsistCars);
}

/// <summary>
/// Durable sidecar store for the versioned session-start seed. The seed is written
/// once with a write-through flush and cannot be silently replaced on restart.
/// </summary>
public static class RailwaySessionStartStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string GetPath(string journalPath) =>
        Path.GetFullPath(journalPath) + ".session-start.json";

    public static async ValueTask PersistAsync(
        string journalPath,
        RailwaySessionStart start,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        ArgumentNullException.ThrowIfNull(start);
        start.Validate();

        var path = GetPath(journalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var expected = JsonSerializer.SerializeToUtf8Bytes(start, JsonOptions);

        await using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        if (stream.Length == 0)
        {
            await stream.WriteAsync(expected, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
            return;
        }

        if (stream.Length > 1024 * 1024)
            throw new InvalidDataException("Railway session seed exceeds the 1 MiB recovery limit.");
        var existing = new byte[checked((int)stream.Length)];
        stream.Position = 0;
        await stream.ReadExactlyAsync(existing, cancellationToken).ConfigureAwait(false);
        if (!existing.AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("Railway session seed already exists and cannot be replaced.");
    }

    public static async ValueTask<RailwaySessionStart> LoadAsync(
        string journalPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        var path = GetPath(journalPath);
        if (!File.Exists(path))
            throw new InvalidDataException("Railway session-start seed is missing; recovery fails closed.");
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length > 1024 * 1024)
            throw new InvalidDataException("Railway session-start seed is empty or exceeds the recovery limit.");
        var start = JsonSerializer.Deserialize<RailwaySessionStart>(bytes, JsonOptions)
            ?? throw new InvalidDataException("Railway session-start seed is null.");
        start.Validate();
        return start;
    }
}
