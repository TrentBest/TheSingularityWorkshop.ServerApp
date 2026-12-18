using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using TheSingularityWorkshop.CiAi;

namespace ServerApp.CiAi;

/// <summary>
/// Bounded summary of the exact profile-named TRX file inside the observed test-results artifact.
/// This is test-result evidence, not a provider job observation or durable evidence decision.
/// </summary>
public sealed record ServerAppCiAiTestResultsEvidence(
    string EntryName,
    int Total,
    int Executed,
    int Passed,
    int Failed,
    int Error,
    int Timeout,
    int Aborted,
    int Inconclusive,
    int NotExecuted,
    string ArchiveSha256,
    int ArchiveSizeBytes)
{
    public bool IsSuccessful =>
        Total > 0 &&
        Executed == Total &&
        Passed == Total &&
        Failed == 0 &&
        Error == 0 &&
        Timeout == 0 &&
        Aborted == 0 &&
        Inconclusive == 0 &&
        NotExecuted == 0;
}

/// <summary>
/// Reads one exact, bounded TRX entry from the host-selected test-results artifact.
/// The profile's leaf entry name is authoritative; arbitrary archive paths are not followed.
/// </summary>
public static class ServerAppCiAiTrxArtifactReader
{
    public const int MaximumArchiveBytes = 32 * 1024 * 1024;
    public const int MaximumEntryBytes = 16 * 1024 * 1024;
    public const int MaximumArchiveEntries = 64;

    private static readonly XNamespace TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static ServerAppCiAiTestResultsEvidence Read(
        ReadOnlyMemory<byte> archiveBytes,
        CiWorkflowObserverProfile profile,
        string archiveSha256)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (archiveBytes.IsEmpty || archiveBytes.Length > MaximumArchiveBytes)
            throw new InvalidDataException("TRX artifact archive is empty or exceeds the host byte bound.");
        if (archiveSha256 is not { Length: 64 } || !archiveSha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("TRX artifact archive digest is malformed.");

        using var input = new MemoryStream(archiveBytes.ToArray(), writable: false);
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: false);
        if (archive.Entries.Count is < 1 or > MaximumArchiveEntries)
            throw new InvalidDataException("TRX artifact archive has an invalid entry count.");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (!names.Add(entry.FullName) ||
                entry.FullName.StartsWith("/", StringComparison.Ordinal) ||
                entry.FullName.Contains('\\') ||
                entry.FullName.Split('/').Any(part => part is "." or ".."))
                throw new InvalidDataException("TRX artifact archive contains duplicate or unsafe entry paths.");
            if (entry.Length < 0 || entry.Length > MaximumEntryBytes)
                throw new InvalidDataException("TRX artifact archive contains an entry outside the host byte bound.");
        }

        var matches = archive.Entries
            .Where(entry => string.Equals(entry.FullName, profile.TrxEntryName, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
            throw new InvalidDataException("TRX artifact archive must contain exactly one profile-named TRX entry.");

        var trxBytes = ReadBounded(matches[0]);
        using var trxStream = new MemoryStream(trxBytes, writable: false);
        using var reader = XmlReader.Create(trxStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumEntryBytes,
            MaxCharactersFromEntities = 0,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        });
        var document = XDocument.Load(reader, LoadOptions.None);
        if (document.Root?.Name != TrxNamespace + "TestRun")
            throw new InvalidDataException("TRX document does not have the expected TestRun root and namespace.");

        var counters = document.Root.Element(TrxNamespace + "ResultSummary")?
            .Element(TrxNamespace + "Counters")
            ?? throw new InvalidDataException("TRX document is missing ResultSummary/Counters.");

        var total = ReadCounter(counters, "total");
        var executed = ReadCounter(counters, "executed");
        var passed = ReadCounter(counters, "passed");
        var failed = ReadCounter(counters, "failed");
        var error = ReadCounter(counters, "error");
        var timeout = ReadCounter(counters, "timeout");
        var aborted = ReadCounter(counters, "aborted");
        var inconclusive = ReadCounter(counters, "inconclusive");
        var notExecuted = ReadCounter(counters, "notExecuted");

        if (total < 0 || executed < 0 || passed < 0 || failed < 0 || error < 0 ||
            timeout < 0 || aborted < 0 || inconclusive < 0 || notExecuted < 0 ||
            executed > total || notExecuted > total || executed + notExecuted > total ||
            passed + failed + error + timeout + aborted + inconclusive > executed)
            throw new InvalidDataException("TRX summary counters are inconsistent or outside valid bounds.");

        return new ServerAppCiAiTestResultsEvidence(
            profile.TrxEntryName,
            total,
            executed,
            passed,
            failed,
            error,
            timeout,
            aborted,
            inconclusive,
            notExecuted,
            archiveSha256.ToLowerInvariant(),
            archiveBytes.Length);
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry)
    {
        using var source = entry.Open();
        using var destination = new MemoryStream((int)Math.Min(entry.Length, MaximumEntryBytes));
        var buffer = new byte[81920];
        var total = 0;
        while (true)
        {
            var read = source.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            total = checked(total + read);
            if (total > MaximumEntryBytes)
                throw new InvalidDataException("TRX entry expands beyond the host byte bound.");
            destination.Write(buffer, 0, read);
        }
        if (total != entry.Length)
            throw new InvalidDataException("TRX entry length does not match its ZIP metadata.");
        return destination.ToArray();
    }

    private static int ReadCounter(XElement counters, string name)
    {
        var value = (string?)counters.Attribute(name);
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            throw new InvalidDataException($"TRX summary counter '{name}' is missing or invalid.");
        return parsed;
    }
}
