using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.Execution;

namespace ServerApp.CiAi;

/// <summary>
/// Append-only, single-process journal for independent verification of durable CiAi notices.
/// This records verification lifecycle only; it never approves evidence or mutates an Execution task.
/// </summary>
public sealed class JsonlServerAppCiAiNoticeVerificationJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<string, ServerAppCiAiNoticeVerificationRecord> _current =
        new(StringComparer.Ordinal);

    public JsonlServerAppCiAiNoticeVerificationJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Verification journal path must be absolute.", nameof(path));

        _path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        Replay();
    }

    public IReadOnlyList<ServerAppCiAiNoticeVerificationRecord> GetAll()
    {
        lock (_gate)
            return _current.Values.OrderBy(value => value.ReceiptId, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Adds a receipt as pending, or returns its existing record on exact replay.</summary>
    public ServerAppCiAiNoticeVerificationRecord Enqueue(
        CiAiArtifactNoticeReceipt receipt,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ValidateReceipt(receipt);
        lock (_gate)
        {
            if (_current.TryGetValue(receipt.ReceiptId, out var existing))
            {
                if (!string.Equals(existing.PayloadSha256, receipt.PayloadSha256, StringComparison.Ordinal))
                    throw new InvalidDataException("A receipt ID cannot be reused with a different payload digest.");
                return existing;
            }

            var record = new ServerAppCiAiNoticeVerificationRecord(
                receipt.ReceiptId, receipt.PayloadSha256, ServerAppCiAiNoticeVerificationState.Pending,
                0, now, now, null, null);
            Append(record);
            return record;
        }
    }

    /// <summary>Records that independent provider/artifact verification and evidence admission completed.</summary>
    public ServerAppCiAiNoticeVerificationRecord MarkVerified(
        string receiptId, string payloadSha256, string admissionId, DateTimeOffset now) =>
        Transition(receiptId, payloadSha256, now, current =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(admissionId);
            if (current.State == ServerAppCiAiNoticeVerificationState.Verified)
            {
                if (!string.Equals(current.AdmissionId, admissionId, StringComparison.Ordinal))
                    throw new InvalidOperationException("A verified receipt cannot be rebound to a different evidence admission.");
                return current;
            }
            if (current.State is ServerAppCiAiNoticeVerificationState.Rejected)
                throw new InvalidOperationException("Rejected notice verification cannot become verified.");
            return current with
            {
                State = ServerAppCiAiNoticeVerificationState.Verified,
                UpdatedAt = now,
                AdmissionId = admissionId,
                LastFailure = null
            };
        });

    /// <summary>Records a permanent contract/trust rejection; no approval or task action follows.</summary>
    public ServerAppCiAiNoticeVerificationRecord MarkRejected(
        string receiptId, string payloadSha256, string reason, DateTimeOffset now) =>
        Transition(receiptId, payloadSha256, now, current =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (current.State == ServerAppCiAiNoticeVerificationState.Verified)
                throw new InvalidOperationException("Verified notice evidence cannot be changed to rejected.");
            if (current.State == ServerAppCiAiNoticeVerificationState.Rejected)
                return current;
            return current with
            {
                State = ServerAppCiAiNoticeVerificationState.Rejected,
                UpdatedAt = now,
                LastFailure = Bound(reason)
            };
        });

    /// <summary>Records a retryable failure without losing the receipt identity or attempt history.</summary>
    public ServerAppCiAiNoticeVerificationRecord MarkRetryableFailure(
        string receiptId, string payloadSha256, string reason, DateTimeOffset now) =>
        Transition(receiptId, payloadSha256, now, current =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (current.State is ServerAppCiAiNoticeVerificationState.Verified or ServerAppCiAiNoticeVerificationState.Rejected)
                return current;
            return current with
            {
                State = ServerAppCiAiNoticeVerificationState.RetryableFailure,
                AttemptCount = checked(current.AttemptCount + 1),
                UpdatedAt = now,
                LastFailure = Bound(reason)
            };
        });

    private ServerAppCiAiNoticeVerificationRecord Transition(
        string receiptId, string payloadSha256, DateTimeOffset now,
        Func<ServerAppCiAiNoticeVerificationRecord, ServerAppCiAiNoticeVerificationRecord> transition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptId);
        ValidateDigest(payloadSha256);
        lock (_gate)
        {
            if (!_current.TryGetValue(receiptId, out var current))
                throw new KeyNotFoundException("Notice receipt must be enqueued before verification can be recorded.");
            if (!string.Equals(current.PayloadSha256, payloadSha256, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Verification transition digest does not match the exact durable receipt.");
            var updated = transition(current);
            if (updated == current)
                return current;
            Append(updated);
            return updated;
        }
    }

    private void Replay()
    {
        if (!File.Exists(_path))
            return;

        var bytes = File.ReadAllBytes(_path);
        if (bytes.Length == 0)
            return;
        if (bytes[^1] != (byte)'\n')
            throw new InvalidDataException("Verification journal has an incomplete final record.");

        var text = new UTF8Encoding(false, true).GetString(bytes);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var record = JsonSerializer.Deserialize<ServerAppCiAiNoticeVerificationRecord>(line, JsonOptions)
                ?? throw new InvalidDataException("Verification journal contains a null record.");
            ValidateRecord(record);
            if (_current.TryGetValue(record.ReceiptId, out var previous))
            {
                if (!string.Equals(previous.PayloadSha256, record.PayloadSha256, StringComparison.Ordinal) ||
                    record.UpdatedAt < previous.UpdatedAt || record.AttemptCount < previous.AttemptCount ||
                    !IsAllowedTransition(previous, record))
                    throw new InvalidDataException("Verification journal replay detected a conflicting, regressing, or illegal transition.");
            }
            else if (record.State != ServerAppCiAiNoticeVerificationState.Pending || record.AttemptCount != 0)
            {
                throw new InvalidDataException("Verification journal must begin each receipt with a pending record.");
            }
            _current[record.ReceiptId] = record;
        }
    }

    private void Append(ServerAppCiAiNoticeVerificationRecord record)
    {
        ValidateRecord(record);
        var line = JsonSerializer.Serialize(record, JsonOptions) + "\n";
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read,
            4096, FileOptions.WriteThrough);
        var bytes = Encoding.UTF8.GetBytes(line);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
        _current[record.ReceiptId] = record;
    }

    private static bool IsAllowedTransition(
        ServerAppCiAiNoticeVerificationRecord previous,
        ServerAppCiAiNoticeVerificationRecord next)
    {
        if (previous.State is ServerAppCiAiNoticeVerificationState.Verified or ServerAppCiAiNoticeVerificationState.Rejected)
            return previous == next;

        return next.State switch
        {
            ServerAppCiAiNoticeVerificationState.Pending => false,
            ServerAppCiAiNoticeVerificationState.RetryableFailure =>
                next.AttemptCount == previous.AttemptCount + 1,
            ServerAppCiAiNoticeVerificationState.Verified =>
                next.AttemptCount == previous.AttemptCount &&
                !string.IsNullOrWhiteSpace(next.AdmissionId),
            ServerAppCiAiNoticeVerificationState.Rejected =>
                next.AttemptCount == previous.AttemptCount,
            _ => false
        };
    }

    private static void ValidateReceipt(CiAiArtifactNoticeReceipt receipt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.ReceiptId);
        ArgumentNullException.ThrowIfNull(receipt.PayloadUtf8);
        ValidateDigest(receipt.PayloadSha256);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(receipt.PayloadUtf8)))
            .ToLowerInvariant();
        if (!string.Equals(digest, receipt.PayloadSha256, StringComparison.Ordinal))
            throw new InvalidDataException("Durable receipt payload does not match its SHA-256 digest.");
    }

    private static void ValidateRecord(ServerAppCiAiNoticeVerificationRecord record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(record.ReceiptId);
        ValidateDigest(record.PayloadSha256);
        if (record.AttemptCount < 0 || record.CreatedAt == default || record.UpdatedAt < record.CreatedAt ||
            !Enum.IsDefined(record.State))
            throw new InvalidDataException("Verification journal record is invalid.");
        if (record.State == ServerAppCiAiNoticeVerificationState.Verified &&
            string.IsNullOrWhiteSpace(record.AdmissionId))
            throw new InvalidDataException("Verified record must identify its durable evidence admission.");
        if (record.State != ServerAppCiAiNoticeVerificationState.Verified && record.AdmissionId is not null)
            throw new InvalidDataException("Only verified records may carry an evidence admission identity.");
    }

    private static void ValidateDigest(string digest)
    {
        if (string.IsNullOrEmpty(digest) || digest.Length != 64 || !digest.All(Uri.IsHexDigit) || digest != digest.ToLowerInvariant())
            throw new InvalidDataException("Verification digest must be a lowercase SHA-256 value.");
    }

    private static string Bound(string value) =>
        value.Length <= 1000 ? value : value[..1000];
}

public enum ServerAppCiAiNoticeVerificationState
{
    Pending,
    RetryableFailure,
    Verified,
    Rejected
}

public sealed record ServerAppCiAiNoticeVerificationRecord(
    string ReceiptId,
    string PayloadSha256,
    ServerAppCiAiNoticeVerificationState State,
    int AttemptCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? AdmissionId,
    string? LastFailure);
