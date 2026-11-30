using System.Text;
using System.Text.Json;

namespace ServerApp.ExecutionHost;

/// <summary>The host-owned lifecycle for one repository's LLM interaction window.</summary>
public enum RepositoryLlmState
{
    Dormant = 0,
    Developing = 1,
    AwaitingResponse = 2,
    ProcessingResponse = 3
}

/// <summary>
/// Identity persisted before an outbound prompt is sent. Every field participates in
/// response admission; inbound data can never create or replace this record.
/// </summary>
public sealed record RepositoryLlmExpectedResponse(
    string RequestId,
    string TaskId,
    string CandidateSha,
    string TurnId,
    string ResponseSchema,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    public RepositoryLlmExpectedResponse Validate()
    {
        static bool Clean(string? value, int max = 256) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);

        if (!Clean(RequestId) || !Clean(TaskId) || !Clean(TurnId) ||
            !Clean(ResponseSchema, 128) ||
            CandidateSha is not { Length: 40 } || !CandidateSha.All(Uri.IsHexDigit) ||
            CreatedAt == default || ExpiresAt <= CreatedAt || ExpiresAt - CreatedAt > TimeSpan.FromDays(7))
            throw new ArgumentException("Expected-response identity and bounded validity window are required.");
        return this;
    }
}

/// <summary>Response envelope presented to the exact-match admission gate.</summary>
public sealed record RepositoryLlmResponse(
    string Repository,
    string RequestId,
    string TaskId,
    string CandidateSha,
    string TurnId,
    string ResponseSchema,
    string ResponseId,
    DateTimeOffset ReceivedAt);

/// <summary>Durable projection of the latest repository LLM lifecycle transition.</summary>
public sealed record RepositoryLlmLifecycleSnapshot(
    string Repository,
    RepositoryLlmState State,
    long Revision,
    RepositoryLlmExpectedResponse? ExpectedResponse,
    string? AcceptedResponseId,
    string? LastDisposition,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Append-only JSONL state journal for the repository LLM lifecycle, coordinated across processes with an exclusive sidecar lock.
/// State 2 is durably appended before this API returns, so callers may send only after
/// PersistExpectedResponseBeforeSend has completed successfully. This class deliberately
/// contains no listener, poller, queue consumer, or provider transport.
/// </summary>
public sealed class JsonlRepositoryLlmLifecycleJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _lockPath;
    private readonly Dictionary<string, RepositoryLlmLifecycleSnapshot> _latest =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usedRequestIds = new(StringComparer.Ordinal);

    public JsonlRepositoryLlmLifecycleJournal(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        _lockPath = _path + ".lock";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
        }
    }

    /// <summary>Creates State 0 explicitly; it does not start or observe any response channel.</summary>
    public RepositoryLlmLifecycleSnapshot InitializeDormant(string repository, DateTimeOffset now)
    {
        ValidateRepository(repository);
        if (now == default)
            throw new ArgumentException("A transition timestamp is required.", nameof(now));
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            if (_latest.TryGetValue(repository, out var existing))
                return existing;
            var snapshot = new RepositoryLlmLifecycleSnapshot(
                repository, RepositoryLlmState.Dormant, 1, null, null, null, now);
            Append(snapshot);
            return snapshot;
        }
    }

    /// <summary>Explicit host-owned State 0 → State 1 start/dispatch decision.</summary>
    public RepositoryLlmLifecycleSnapshot StartDevelopment(string repository, DateTimeOffset now)
    {
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            var current = GetRequired(repository);
            RequireState(current, RepositoryLlmState.Dormant);
            return Append(current with
            {
                State = RepositoryLlmState.Developing,
                Revision = current.Revision + 1,
                UpdatedAt = RequireTime(now),
                LastDisposition = null
            });
        }
    }

    /// <summary>
    /// Durably records State 2 and the exact expected response identity. The caller must
    /// not send the outbound prompt until this method has returned successfully.
    /// </summary>
    public RepositoryLlmLifecycleSnapshot PersistExpectedResponseBeforeSend(
        string repository,
        RepositoryLlmExpectedResponse expected,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(expected);
        expected.Validate();
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            var current = GetRequired(repository);
            RequireState(current, RepositoryLlmState.Developing);
            if (_usedRequestIds.Contains(expected.RequestId))
                throw new InvalidOperationException("A terminal or completed request identity cannot be reused.");
            if (expected.CreatedAt > now || expected.ExpiresAt <= now)
                throw new ArgumentException("Expected response must be active at the persistence time.", nameof(expected));
            return Append(current with
            {
                State = RepositoryLlmState.AwaitingResponse,
                Revision = current.Revision + 1,
                ExpectedResponse = expected,
                AcceptedResponseId = null,
                LastDisposition = null,
                UpdatedAt = RequireTime(now)
            });
        }
    }

    /// <summary>
    /// Admits only the response matching every persisted identity field. Unknown, stale,
    /// duplicate, unsolicited, out-of-order, and mismatched responses return false without
    /// changing state or invoking any downstream processing.
    /// </summary>
    public bool TryAcceptExactResponse(
        string repository,
        RepositoryLlmResponse response,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(response);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            if (!_latest.TryGetValue(repository, out var current) ||
                current.State != RepositoryLlmState.AwaitingResponse ||
                current.ExpectedResponse is not { } expected ||
                now == default || now < expected.CreatedAt || now >= expected.ExpiresAt ||
                response.ReceivedAt == default || response.ReceivedAt > now ||
                !string.Equals(response.Repository, current.Repository, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(response.RequestId, expected.RequestId, StringComparison.Ordinal) ||
                !string.Equals(response.TaskId, expected.TaskId, StringComparison.Ordinal) ||
                !string.Equals(response.CandidateSha, expected.CandidateSha, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(response.TurnId, expected.TurnId, StringComparison.Ordinal) ||
                !string.Equals(response.ResponseSchema, expected.ResponseSchema, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(response.ResponseId) || response.ResponseId.Length > 256 ||
                response.ResponseId.Any(char.IsControl) ||
                response.ReceivedAt < expected.CreatedAt || response.ReceivedAt >= expected.ExpiresAt)
                return false;

            Append(current with
            {
                State = RepositoryLlmState.ProcessingResponse,
                Revision = current.Revision + 1,
                AcceptedResponseId = response.ResponseId,
                UpdatedAt = RequireTime(now)
            });
            return true;
        }
    }

    /// <summary>
    /// Completes State 3 after the response has been validated and every proposed operation
    /// has received a host-policy/approval disposition. No operation is executed by this journal.
    /// </summary>
    public RepositoryLlmLifecycleSnapshot CompleteResponseProcessing(
        string repository,
        string acceptedResponseId,
        bool continueDevelopment,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(acceptedResponseId);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            var current = GetRequired(repository);
            RequireState(current, RepositoryLlmState.ProcessingResponse);
            if (!string.Equals(current.AcceptedResponseId, acceptedResponseId, StringComparison.Ordinal))
                throw new InvalidOperationException("Completion must name the exact admitted response.");
            return Append(current with
            {
                State = continueDevelopment ? RepositoryLlmState.Developing : RepositoryLlmState.Dormant,
                Revision = current.Revision + 1,
                ExpectedResponse = null,
                AcceptedResponseId = null,
                LastDisposition = "processed",
                UpdatedAt = RequireTime(now)
            });
        }
    }

    /// <summary>
    /// Records a terminal response disposition and returns to State 1. A retry must create
    /// a new request/turn identity; the expired or cancelled identity is never reactivated.
    /// </summary>
    public RepositoryLlmLifecycleSnapshot TerminateExpectedResponse(
        string repository,
        string requestId,
        string disposition,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        if (disposition is not ("timeout" or "cancelled"))
            throw new ArgumentOutOfRangeException(
                nameof(disposition),
                "Only host-owned timeout and cancellation are valid pre-admission terminal dispositions.");
        var transitionAt = RequireTime(now);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            var current = GetRequired(repository);
            RequireState(current, RepositoryLlmState.AwaitingResponse);
            if (current.ExpectedResponse is not { } expected ||
                !string.Equals(expected.RequestId, requestId, StringComparison.Ordinal))
                throw new InvalidOperationException("Disposition must name the exact outstanding request.");
            if (disposition == "timeout" && transitionAt < expected.ExpiresAt)
                throw new InvalidOperationException("Timeout cannot be recorded before the expected response expires.");
            return Append(current with
            {
                State = RepositoryLlmState.Developing,
                Revision = current.Revision + 1,
                ExpectedResponse = null,
                AcceptedResponseId = null,
                LastDisposition = disposition,
                UpdatedAt = transitionAt
            });
        }
    }

    public RepositoryLlmLifecycleSnapshot Get(string repository)
    {
        ValidateRepository(repository);
        lock (_gate)
        {
            using var journalLock = AcquireInterprocessLock();
            Replay();
            return GetRequired(repository);
        }
    }

    private RepositoryLlmLifecycleSnapshot GetRequired(string repository)
    {
        ValidateRepository(repository);
        return _latest.TryGetValue(repository, out var snapshot)
            ? snapshot
            : throw new KeyNotFoundException($"Repository lifecycle '{repository}' has not been initialized.");
    }

    private RepositoryLlmLifecycleSnapshot Append(RepositoryLlmLifecycleSnapshot snapshot)
    {
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.WriteLine(json);
        writer.Flush();
        stream.Flush(flushToDisk: true);
        if (snapshot.State == RepositoryLlmState.AwaitingResponse)
            _usedRequestIds.Add(snapshot.ExpectedResponse!.RequestId);
        _latest[snapshot.Repository] = snapshot;
        return snapshot;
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
        _latest.Clear();
        _usedRequestIds.Clear();
        if (!File.Exists(_path))
            return;

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 0)
        {
            stream.Position = stream.Length - 1;
            if (stream.ReadByte() != 10)
                throw new InvalidDataException("Repository LLM lifecycle journal has an incomplete final record.");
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
                var snapshot = JsonSerializer.Deserialize<RepositoryLlmLifecycleSnapshot>(line, JsonOptions)
                    ?? throw new InvalidDataException("Null repository lifecycle snapshot.");
                ValidateSnapshot(snapshot);
                if (_latest.TryGetValue(snapshot.Repository, out var previous))
                {
                    if (snapshot.Revision != previous.Revision + 1 ||
                        !IsValidTransition(previous, snapshot))
                        throw new InvalidDataException("Repository lifecycle history is conflicting or discontinuous.");
                }
                else if (snapshot.State != RepositoryLlmState.Dormant || snapshot.Revision != 1 ||
                    snapshot.ExpectedResponse is not null || snapshot.AcceptedResponseId is not null)
                    throw new InvalidDataException("Repository lifecycle must begin in State 0.");
                if (snapshot.State == RepositoryLlmState.AwaitingResponse &&
                    !_usedRequestIds.Add(snapshot.ExpectedResponse!.RequestId))
                    throw new InvalidDataException("A repository LLM request identity was reused.");
                _latest[snapshot.Repository] = snapshot;
            }
            catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException($"Repository lifecycle journal record {lineNumber} is invalid.", exception);
            }
        }
    }

    private static bool IsValidTransition(
        RepositoryLlmLifecycleSnapshot previous,
        RepositoryLlmLifecycleSnapshot next)
    {
        if (!string.Equals(previous.Repository, next.Repository, StringComparison.OrdinalIgnoreCase) ||
            next.UpdatedAt < previous.UpdatedAt)
            return false;

        return (previous.State, next.State) switch
        {
            (RepositoryLlmState.Dormant, RepositoryLlmState.Developing) =>
                next.ExpectedResponse is null && next.AcceptedResponseId is null,
            (RepositoryLlmState.Developing, RepositoryLlmState.AwaitingResponse) =>
                next.ExpectedResponse is not null && next.AcceptedResponseId is null,
            (RepositoryLlmState.AwaitingResponse, RepositoryLlmState.ProcessingResponse) =>
                previous.ExpectedResponse == next.ExpectedResponse &&
                !string.IsNullOrWhiteSpace(next.AcceptedResponseId),
            (RepositoryLlmState.AwaitingResponse, RepositoryLlmState.Developing) =>
                next.ExpectedResponse is null && next.AcceptedResponseId is null &&
                next.LastDisposition is "timeout" or "cancelled",
            (RepositoryLlmState.ProcessingResponse, RepositoryLlmState.Developing or RepositoryLlmState.Dormant) =>
                next.ExpectedResponse is null && next.AcceptedResponseId is null &&
                next.LastDisposition == "processed",
            _ => false
        };
    }

    private static void ValidateSnapshot(RepositoryLlmLifecycleSnapshot snapshot)
    {
        ValidateRepository(snapshot.Repository);
        if (!Enum.IsDefined(snapshot.State) || snapshot.Revision <= 0 || snapshot.UpdatedAt == default)
            throw new ArgumentException("Repository lifecycle snapshot is invalid.");
        snapshot.ExpectedResponse?.Validate();
        if (snapshot.State == RepositoryLlmState.AwaitingResponse && snapshot.ExpectedResponse is null ||
            snapshot.State == RepositoryLlmState.ProcessingResponse &&
                (snapshot.ExpectedResponse is null || string.IsNullOrWhiteSpace(snapshot.AcceptedResponseId)) ||
            snapshot.State is RepositoryLlmState.Dormant or RepositoryLlmState.Developing &&
                (snapshot.ExpectedResponse is not null || snapshot.AcceptedResponseId is not null))
            throw new ArgumentException("Repository lifecycle state does not match its persisted response identity.");
    }

    private static void RequireState(RepositoryLlmLifecycleSnapshot snapshot, RepositoryLlmState expected)
    {
        if (snapshot.State != expected)
            throw new InvalidOperationException($"Expected repository lifecycle state {expected}, found {snapshot.State}.");
    }

    private static DateTimeOffset RequireTime(DateTimeOffset now) =>
        now == default ? throw new ArgumentException("A transition timestamp is required.", nameof(now)) : now;

    private static void ValidateRepository(string repository)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        var parts = repository.Split('/');
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Length > 100 || part.Any(char.IsControl)))
            throw new ArgumentException("Repository identity must use owner/name form.", nameof(repository));
    }
}
