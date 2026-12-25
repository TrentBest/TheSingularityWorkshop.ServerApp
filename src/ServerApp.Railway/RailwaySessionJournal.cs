using System.Text;
using System.Text.Json;
using ServerApp.Core;

namespace ServerApp.Railway;

/// <summary>
/// Durable, single-writer JSONL journal for accepted railway commands and Physics observations.
/// Each append crosses a write-through disk flush before returning. Recovery repairs only an
/// incomplete final line; complete malformed records fail closed.
/// </summary>
/// <remarks>
/// One process must own a journal path at a time. This journal restores command idempotency and
/// observation history; restoring the complete Physics integrator state remains a separate step.
/// </remarks>
public sealed class RailwaySessionJournal : IAsyncDisposable
{
    private const byte LineFeed = 10;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly FileStream _stream;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<RailwaySessionJournalRecord> _records;
    private readonly Dictionary<string, SessionIndex> _sessions = new(StringComparer.Ordinal);
    private bool _disposed;

    private RailwaySessionJournal(string path, FileStream stream, List<RailwaySessionJournalRecord> records)
    {
        _stream = stream;
        _records = records;
        foreach (var record in records)
            Apply(record);
    }

    public static async ValueTask<RailwaySessionJournal> OpenAsync(
        string journalPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        var path = Path.GetFullPath(journalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        RepairIncompleteTail(path);

        // FileShare.Read prevents a second writer while allowing readers to inspect the journal.
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read,
            16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);
        try
        {
            var records = await ReadRecordsAsync(path, cancellationToken).ConfigureAwait(false);
            return new RailwaySessionJournal(path, stream, records);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public IReadOnlyList<RailwaySessionJournalRecord> Snapshot()
    {
        _gate.Wait();
        try { return _records.ToArray(); }
        finally { _gate.Release(); }
    }

    public async ValueTask AppendAcceptedIntentAsync(
        RailwayScenarioIdentity scenario,
        RailwayControllerIntent intent,
        RailwayObservationAudience trustedAudience = RailwayObservationAudience.Player,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        ArgumentNullException.ThrowIfNull(intent);
        scenario.Validate();
        intent.Validate();
        if (!Enum.IsDefined(trustedAudience))
            throw new ArgumentOutOfRangeException(nameof(trustedAudience));
        await AppendAsync(new RailwaySessionJournalRecord(
            0, RailwaySessionJournalEvent.CommandAccepted, intent.SessionId, scenario, intent, null)
            { Audience = trustedAudience },
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask AppendObservationAsync(
        RailwayStepObservationEnvelope observation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        observation.Validate();
        await AppendAsync(new RailwaySessionJournalRecord(
            0, RailwaySessionJournalEvent.ObservationProduced, observation.SessionId,
            observation.Scenario, null, observation), cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            await _stream.FlushAsync().ConfigureAwait(false);
            _stream.Flush(flushToDisk: true);
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask AppendAsync(
        RailwaySessionJournalRecord proposed,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var next = proposed with { JournalSequence = checked(_records.Count + 1) };
            ValidateTransition(next);
            var payload = JsonSerializer.SerializeToUtf8Bytes(next, JsonOptions);
            await _stream.WriteAsync(payload, CancellationToken.None).ConfigureAwait(false);
            await _stream.WriteAsync(new byte[] { LineFeed }, CancellationToken.None).ConfigureAwait(false);
            // Do not allow cancellation to interrupt the durability barrier after writing starts.
            await _stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            _stream.Flush(flushToDisk: true);
            Apply(next);
            _records.Add(next);
        }
        finally { _gate.Release(); }
    }

    private void ValidateTransition(RailwaySessionJournalRecord record)
    {
        if (record.JournalSequence != _records.Count + 1)
            throw new InvalidOperationException("Journal sequence is not contiguous.");
        record.Scenario.Validate();
        if (!_sessions.TryGetValue(record.SessionId, out var session))
        {
            if (record.Event != RailwaySessionJournalEvent.CommandAccepted ||
                record.Intent is null || record.Observation is not null ||
                record.Audience is null || !Enum.IsDefined(record.Audience.Value) ||
                record.Intent.Sequence != 1)
                throw new InvalidOperationException("A session must begin with its first accepted command.");
            if (!string.Equals(record.Intent.SessionId, record.SessionId, StringComparison.Ordinal))
                throw new InvalidOperationException("Command session identity does not match the journal record.");
            return;
        }

        if (session.Scenario != record.Scenario)
            throw new InvalidOperationException("A session cannot change its pinned scenario identity.");
        if (record.Event == RailwaySessionJournalEvent.CommandAccepted)
        {
            var intent = record.Intent ?? throw new InvalidOperationException("Accepted command record has no intent.");
            if (record.Observation is not null || record.Audience is null ||
                !Enum.IsDefined(record.Audience.Value) ||
                !string.Equals(intent.SessionId, record.SessionId, StringComparison.Ordinal))
                throw new InvalidOperationException("Accepted command record is malformed.");
            if (session.Commands.TryGetValue(intent.IdempotencyKey, out var prior))
            {
                if (prior != intent)
                    throw new InvalidOperationException("Idempotency key was reused with a different command.");
                throw new InvalidOperationException("Exact retries are acknowledged from recovered state, not journaled twice.");
            }
            if (intent.Sequence != session.LastCommandSequence + 1)
                throw new InvalidOperationException("Accepted command sequence is not contiguous.");
        }
        else if (record.Event == RailwaySessionJournalEvent.ObservationProduced)
        {
            var observation = record.Observation ?? throw new InvalidOperationException("Observation record has no envelope.");
            if (record.Intent is not null || record.Audience is not null ||
                !string.Equals(observation.SessionId, record.SessionId, StringComparison.Ordinal) ||
                observation.Scenario != record.Scenario)
                throw new InvalidOperationException("Observation record is malformed.");
            observation.Validate();
            if (observation.AcceptedCommandSequence > session.LastCommandSequence ||
                observation.StepIndex <= session.LastObservationStep)
                throw new InvalidOperationException("Observation sequence is ahead of admitted commands or not increasing.");
        }
        else
        {
            throw new InvalidOperationException("Unknown railway journal event.");
        }
    }

    private void Apply(RailwaySessionJournalRecord record)
    {
        if (!_sessions.TryGetValue(record.SessionId, out var session))
        {
            session = new SessionIndex(record.Scenario);
            _sessions.Add(record.SessionId, session);
        }

        if (record.Event == RailwaySessionJournalEvent.CommandAccepted)
        {
            var intent = record.Intent!;
            session.Commands.Add(intent.IdempotencyKey, intent);
            session.LastCommandSequence = intent.Sequence;
        }
        else
        {
            session.LastObservationStep = record.Observation!.StepIndex;
        }
    }

    private static async ValueTask<List<RailwaySessionJournalRecord>> ReadRecordsAsync(
        string path, CancellationToken cancellationToken)
    {
        var records = new List<RailwaySessionJournalRecord>();
        if (!File.Exists(path)) return records;
        var lines = await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false);
        var sessions = new Dictionary<string, (RailwayScenarioIdentity Scenario,
            long LastCommand, long LastStep, Dictionary<string, RailwayControllerIntent> Commands)>(StringComparer.Ordinal);
        long expectedSequence = 1;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                throw new InvalidDataException("Railway journal contains an empty complete record.");
            var record = JsonSerializer.Deserialize<RailwaySessionJournalRecord>(line, JsonOptions)
                ?? throw new InvalidDataException("Railway journal record is null.");
            if (record.JournalSequence != expectedSequence++)
                throw new InvalidDataException("Railway journal sequence is not contiguous.");
            record.Scenario.Validate();
            if (!sessions.TryGetValue(record.SessionId, out var session))
            {
                if (record.Event != RailwaySessionJournalEvent.CommandAccepted ||
                    record.Intent is null || record.Intent.Sequence != 1 ||
                    record.Intent.SessionId != record.SessionId || record.Audience is null ||
                    !Enum.IsDefined(record.Audience.Value))
                    throw new InvalidDataException("Railway session does not begin with command sequence one.");
                session = (record.Scenario, 0, -1, new Dictionary<string, RailwayControllerIntent>(StringComparer.Ordinal));
            }
            if (session.Scenario != record.Scenario)
                throw new InvalidDataException("Railway session scenario identity changed in the journal.");
            if (record.Event == RailwaySessionJournalEvent.CommandAccepted)
            {
                var intent = record.Intent ?? throw new InvalidDataException("Missing accepted intent.");
                intent.Validate();
                if (intent.SessionId != record.SessionId || intent.Sequence != session.LastCommand + 1 ||
                    !session.Commands.TryAdd(intent.IdempotencyKey, intent) || record.Observation is not null ||
                    record.Audience is null || !Enum.IsDefined(record.Audience.Value))
                    throw new InvalidDataException("Invalid or duplicate accepted command in railway journal.");
                session.LastCommand = intent.Sequence;
            }
            else if (record.Event == RailwaySessionJournalEvent.ObservationProduced)
            {
                var observation = record.Observation ?? throw new InvalidDataException("Missing Physics observation.");
                observation.Validate();
                if (record.Intent is not null || record.Audience is not null ||
                    observation.SessionId != record.SessionId ||
                    observation.Scenario != record.Scenario ||
                    observation.AcceptedCommandSequence > session.LastCommand ||
                    observation.StepIndex <= session.LastStep)
                    throw new InvalidDataException("Invalid Physics observation ordering in railway journal.");
                session.LastStep = observation.StepIndex;
            }
            else throw new InvalidDataException("Unknown railway journal event.");
            sessions[record.SessionId] = session;
            records.Add(record);
        }
        return records;
    }

    private static void RepairIncompleteTail(string path)
    {
        if (!File.Exists(path)) return;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (stream.Length == 0) return;
        stream.Position = stream.Length - 1;
        if (stream.ReadByte() == LineFeed) return;
        var position = stream.Length - 1;
        while (position >= 0)
        {
            stream.Position = position;
            if (stream.ReadByte() == LineFeed)
            {
                stream.SetLength(position + 1);
                stream.Flush(flushToDisk: true);
                return;
            }
            position--;
        }
        stream.SetLength(0);
        stream.Flush(flushToDisk: true);
    }

    private sealed class SessionIndex(RailwayScenarioIdentity scenario)
    {
        public RailwayScenarioIdentity Scenario { get; } = scenario;
        public Dictionary<string, RailwayControllerIntent> Commands { get; } = new(StringComparer.Ordinal);
        public long LastCommandSequence { get; set; }
        public long LastObservationStep { get; set; } = -1;
    }
}

public enum RailwaySessionJournalEvent
{
    CommandAccepted,
    ObservationProduced
}

public sealed record RailwaySessionJournalRecord(
    long JournalSequence,
    RailwaySessionJournalEvent Event,
    string SessionId,
    RailwayScenarioIdentity Scenario,
    RailwayControllerIntent? Intent,
    RailwayStepObservationEnvelope? Observation)
{
    /// <summary>Trusted host-derived audience persisted with accepted intent, never supplied by the browser.</summary>
    public RailwayObservationAudience? Audience { get; init; }
}
