using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.CiAi;

namespace ServerApp.CiAi;

/// <summary>
/// Durable admission receipt for one exact provider run attempt. PacketJson is the exact
/// canonical serialization committed by this host; a producer notice is never sufficient
/// to create this receipt.
/// </summary>
public sealed record ServerAppCiAiEvidenceAdmissionReceipt(
    string Repository,
    long RunId,
    int RunAttempt,
    string PacketSha256,
    string PacketJson,
    DateTimeOffset AdmittedAt);

public enum ServerAppCiAiEvidenceAdmissionDisposition
{
    Accepted = 0,
    Duplicate = 1,
    Conflict = 2
}

public sealed record ServerAppCiAiEvidenceAdmissionResult(
    ServerAppCiAiEvidenceAdmissionDisposition Disposition,
    ServerAppCiAiEvidenceAdmissionReceipt Receipt);

/// <summary>
/// Append-only, cross-process JSONL admission ledger. Admission is keyed by exact
/// repository/run/attempt identity. Exact packet retries return the original receipt;
/// changed bytes for that identity conflict. Every append is flushed to stable storage
/// before success is returned. Replay rejects incomplete or contradictory history.
/// This ledger does not imply human approval or mutate an Execution task.
/// </summary>
public sealed class JsonlServerAppCiAiEvidenceAdmissionLedger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _lockPath;
    private readonly Dictionary<(string Repository, long RunId, int Attempt), ServerAppCiAiEvidenceAdmissionReceipt> _receipts = new();

    public JsonlServerAppCiAiEvidenceAdmissionLedger(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _lockPath = _path + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
        }
    }

    public ServerAppCiAiEvidenceAdmissionResult Admit(
        ServerAppCiAiProviderRunRequest request,
        CiWorkflowEvidencePacket packet,
        DateTimeOffset admittedAt)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(packet);
        request.Validate();
        if (admittedAt == default)
            throw new ArgumentException("A durable admission timestamp is required.", nameof(admittedAt));

        if (!string.Equals(packet.Repository, request.Repository, StringComparison.OrdinalIgnoreCase) ||
            packet.RunId != request.RunId || packet.RunAttempt != request.RunAttempt ||
            !string.Equals(packet.WorkflowPath, request.WorkflowPath, StringComparison.Ordinal) ||
            !string.Equals(packet.ObservedRun.WorkflowSha, request.ProviderHeadSha, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Canonical packet does not match the exact host-bound repository, workflow, run, attempt, and provider head.");

        var packetJson = packet.ToJson(indented: false);
        var packetHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(packetJson))).ToLowerInvariant();
        var key = (request.Repository.ToLowerInvariant(), request.RunId, request.RunAttempt);

        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            if (_receipts.TryGetValue(key, out var existing))
            {
                var same = string.Equals(existing.PacketSha256, packetHash, StringComparison.Ordinal) &&
                    string.Equals(existing.PacketJson, packetJson, StringComparison.Ordinal);
                return new ServerAppCiAiEvidenceAdmissionResult(
                    same ? ServerAppCiAiEvidenceAdmissionDisposition.Duplicate : ServerAppCiAiEvidenceAdmissionDisposition.Conflict,
                    existing);
            }

            var receipt = new ServerAppCiAiEvidenceAdmissionReceipt(
                request.Repository, request.RunId, request.RunAttempt, packetHash, packetJson, admittedAt);
            Append(receipt);
            return new ServerAppCiAiEvidenceAdmissionResult(
                ServerAppCiAiEvidenceAdmissionDisposition.Accepted, receipt);
        }
    }

    public IReadOnlyList<ServerAppCiAiEvidenceAdmissionReceipt> GetAll()
    {
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            return _receipts.Values
                .OrderBy(item => item.Repository, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.RunId)
                .ThenBy(item => item.RunAttempt)
                .ToArray();
        }
    }

    public ServerAppCiAiEvidenceAdmissionReceipt? Get(string repository, long runId, int runAttempt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        if (runId <= 0) throw new ArgumentOutOfRangeException(nameof(runId));
        if (runAttempt <= 0) throw new ArgumentOutOfRangeException(nameof(runAttempt));
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            return _receipts.GetValueOrDefault((repository.ToLowerInvariant(), runId, runAttempt));
        }
    }
    private void Append(ServerAppCiAiEvidenceAdmissionReceipt receipt)
    {
        var json = JsonSerializer.Serialize(receipt, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
        _receipts.Add((receipt.Repository.ToLowerInvariant(), receipt.RunId, receipt.RunAttempt), receipt);
    }

    private FileStream AcquireInterprocessLock()
    {
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(10);
            }
        }
    }

    private void Replay()
    {
        _receipts.Clear();
        if (!File.Exists(_path))
            return;

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("CiAi evidence admission journal has an incomplete final record.");
            stream.Position = 0;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        string? line;
        var lineNumber = 0;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            try
            {
                var receipt = JsonSerializer.Deserialize<ServerAppCiAiEvidenceAdmissionReceipt>(line, JsonOptions)
                    ?? throw new InvalidDataException("Null CiAi evidence admission receipt.");
                ValidateReceipt(receipt);
                var key = (receipt.Repository.ToLowerInvariant(), receipt.RunId, receipt.RunAttempt);
                if (!_receipts.TryAdd(key, receipt))
                    throw new InvalidDataException("CiAi evidence admission history contains a duplicate run-attempt identity.");
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException($"CiAi evidence admission journal record {lineNumber} is invalid.", exception);
            }
        }
    }

    private static void ValidateReceipt(ServerAppCiAiEvidenceAdmissionReceipt receipt)
    {
        var parts = receipt.Repository.Split('/');
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Length > 100 || part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_')) ||
            receipt.RunId <= 0 || receipt.RunAttempt <= 0 || receipt.AdmittedAt == default ||
            string.IsNullOrEmpty(receipt.PacketJson) || receipt.PacketSha256 is not { Length: 64 } ||
            !receipt.PacketSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("CiAi evidence admission receipt identity is invalid.");

        using var document = JsonDocument.Parse(receipt.PacketJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("contractVersion", out var contractVersion) ||
            !contractVersion.TryGetInt32(out var version) || version != CiWorkflowEvidencePacket.CurrentContractVersion ||
            !root.TryGetProperty("schema", out var schema) || schema.GetString() != CiWorkflowEvidencePacket.CurrentSchema ||
            !root.TryGetProperty("observedRun", out var observed) || observed.ValueKind != JsonValueKind.Object ||
            !observed.TryGetProperty("repository", out var observedRepository) || observedRepository.GetString() != receipt.Repository ||
            !observed.TryGetProperty("runId", out var observedRunId) || observedRunId.GetInt64() != receipt.RunId ||
            !observed.TryGetProperty("runAttempt", out var observedAttempt) || observedAttempt.GetInt32() != receipt.RunAttempt ||
            !observed.TryGetProperty("workflowPath", out var observedWorkflow) || observedWorkflow.GetString() is null)
            throw new InvalidDataException("Durable packet does not identify the receipt's canonical V1 run attempt.");

        var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(receipt.PacketJson))).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actual), Convert.FromHexString(receipt.PacketSha256)))
            throw new InvalidDataException("CiAi evidence admission packet bytes do not match their durable SHA-256.");
    }
}
