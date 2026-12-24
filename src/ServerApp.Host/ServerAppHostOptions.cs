using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;

namespace ServerApp.Host;

/// <summary>
/// Fail-closed configuration for the first ServerApp HTTP host. This host intentionally
/// binds only to a numeric loopback address until a separately approved HTTPS ingress exists.
/// </summary>
public sealed record ServerAppHostOptions(
    string LoopbackAddress,
    int Port,
    string RequestTaskMappingJournalPath,
    string NoticeReceiptLedgerPath,
    string ReceiverIdentity,
    long MaximumArtifactBytes,
    TimeSpan ClockSkew)
{
    public string RailwaySessionDirectory { get; init; } =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "railway-sessions"));
    public const long MaximumSupportedArtifactBytes = 64 * 1024 * 1024;

    public string ListenUrl =>
        new UriBuilder(Uri.UriSchemeHttp, LoopbackAddress, Port).Uri.GetLeftPart(UriPartial.Authority);

    public static ServerAppHostOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var addressText = configuration["ServerApp:Hosting:LoopbackAddress"] ?? IPAddress.Loopback.ToString();
        if (!IPAddress.TryParse(addressText, out var address) || !IPAddress.IsLoopback(address))
            throw new InvalidOperationException(
                "ServerApp host binding must be a numeric loopback address; wildcard and external interfaces are forbidden.");

        var port = ReadInteger(configuration, "ServerApp:Hosting:Port", 5080, 1, 65535);
        var mappingPath = RequiredAbsolutePath(configuration, "ServerApp:CiAi:RequestTaskMappingJournalPath");
        var receiptPath = RequiredAbsolutePath(configuration, "ServerApp:CiAi:NoticeReceiptLedgerPath");
        if (string.Equals(mappingPath, receiptPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dispatch mappings and notice receipts must use distinct journal files.");

        var receiverIdentity = Required(configuration, "ServerApp:CiAi:ReceiverIdentity");
        if (receiverIdentity.Length > 128 ||
            receiverIdentity.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new InvalidOperationException("CiAi receiver identity must be a bounded, whitespace-free identity token.");

        var maximumArtifactBytes = ReadLong(
            configuration, "ServerApp:CiAi:MaximumArtifactBytes", MaximumSupportedArtifactBytes,
            1, MaximumSupportedArtifactBytes);
        var clockSkewSeconds = ReadInteger(configuration, "ServerApp:CiAi:ClockSkewSeconds", 30, 0, 120);
        var railwaySessionDirectory = configuration["ServerApp:Railway:SessionDirectory"] ??
            Path.Combine(AppContext.BaseDirectory, "data", "railway-sessions");
        if (!Path.IsPathFullyQualified(railwaySessionDirectory))
            throw new InvalidOperationException("Railway session directory must be an absolute path.");
        railwaySessionDirectory = Path.GetFullPath(railwaySessionDirectory);

        return new ServerAppHostOptions(
            address.ToString(),
            port,
            mappingPath,
            receiptPath,
            receiverIdentity,
            maximumArtifactBytes,
            TimeSpan.FromSeconds(clockSkewSeconds))
        {
            RailwaySessionDirectory = railwaySessionDirectory
        };
    }

    private static string RequiredAbsolutePath(IConfiguration configuration, string key)
    {
        var value = Required(configuration, key);
        if (!Path.IsPathFullyQualified(value))
            throw new InvalidOperationException($"Host persistence setting '{key}' must be an absolute path.");
        return Path.GetFullPath(value);
    }

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Required ServerApp host setting '{key}' is not configured.");
    }

    private static int ReadInteger(IConfiguration configuration, string key, int fallback, int minimum, int maximum)
    {
        var raw = configuration[key];
        if (raw is null) return fallback;
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value < minimum || value > maximum)
            throw new InvalidOperationException($"ServerApp host setting '{key}' must be between {minimum} and {maximum}.");
        return value;
    }

    private static long ReadLong(IConfiguration configuration, string key, long fallback, long minimum, long maximum)
    {
        var raw = configuration[key];
        if (raw is null) return fallback;
        if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            value < minimum || value > maximum)
            throw new InvalidOperationException($"ServerApp host setting '{key}' must be between {minimum} and {maximum}.");
        return value;
    }
}
