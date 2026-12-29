using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ServerApp.Core;

namespace ServerApp.Railway;

/// <summary>
/// Host-owned registry that serializes each railway session's durable command/Physics
/// operation. A command is flushed before Physics advances, and its observation is
/// flushed before the caller receives an acknowledgement.
/// </summary>
/// <remarks>
/// This is an in-process registry over single-writer journals, not a network endpoint
/// or cross-machine scheduler. Callers must supply an audience already derived from
/// authenticated host identity; browser payloads must never select it.
/// </remarks>
public sealed class RailwaySessionRegistry : IAsyncDisposable
{
    private readonly string _sessionDirectory;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _sessionGates =
        new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SessionEntry> _sessions =
        new(StringComparer.Ordinal);
    private bool _disposed;

    public RailwaySessionRegistry(string sessionDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDirectory);
        _sessionDirectory = Path.GetFullPath(sessionDirectory);
        Directory.CreateDirectory(_sessionDirectory);
    }

    public async ValueTask CreateAsync(
        RailwaySessionStart start,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(start);
        start.Validate();
        ThrowIfDisposed();

        var gate = _sessionGates.GetOrAdd(start.SessionId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var journalPath = GetJournalPath(start.SessionId);
            await RailwaySessionStartStore.PersistAsync(journalPath, start, cancellationToken)
                .ConfigureAwait(false);

            if (_sessions.ContainsKey(start.SessionId)) return;
            var entry = await OpenRestoredEntryAsync(journalPath, start.SessionId, cancellationToken)
                .ConfigureAwait(false);
            if (!_sessions.TryAdd(start.SessionId, entry))
                await entry.Journal.DisposeAsync().ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async ValueTask RestoreAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ThrowIfDisposed();

        var gate = _sessionGates.GetOrAdd(sessionId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (_sessions.ContainsKey(sessionId)) return;
            var entry = await OpenRestoredEntryAsync(GetJournalPath(sessionId), sessionId, cancellationToken)
                .ConfigureAwait(false);
            if (!_sessions.TryAdd(sessionId, entry))
                await entry.Journal.DisposeAsync().ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async ValueTask<Guid> GetOwnerProfileIdAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await RestoreAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var start = await RailwaySessionStartStore.LoadAsync(
            GetJournalPath(sessionId), cancellationToken).ConfigureAwait(false);
        return start.OwnerProfileId;
    }

    /// <summary>
    /// Returns a bounded, immutable page of durable Physics observations after the
    /// supplied step cursor. This read never advances the simulation.
    /// </summary>
    public async ValueTask<IReadOnlyList<RailwayStepObservationEnvelope>> ReadObservationsAsync(
        string sessionId,
        long afterStepIndex = -1,
        int limit = 64,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (afterStepIndex < -1) throw new ArgumentOutOfRangeException(nameof(afterStepIndex));
        if (limit is < 1 or > 128) throw new ArgumentOutOfRangeException(nameof(limit));
        await RestoreAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var gate = _sessionGates.GetOrAdd(sessionId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return _sessions[sessionId].Journal.Snapshot()
                .Where(record => record.Event == RailwaySessionJournalEvent.ObservationProduced)
                .Select(record => record.Observation!)
                .Where(observation => observation.StepIndex > afterStepIndex)
                .OrderBy(observation => observation.StepIndex)
                .Take(limit)
                .ToArray();
        }
        finally { gate.Release(); }
    }

    public async ValueTask<RailwaySessionCommandResult> TryAdvanceAsync(
        RailwayControllerIntent intent,
        RailwayObservationAudience trustedAudience,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(intent);
        intent.Validate();
        if (!Enum.IsDefined(trustedAudience))
            throw new ArgumentOutOfRangeException(nameof(trustedAudience));
        await RestoreAsync(intent.SessionId, cancellationToken).ConfigureAwait(false);

        var gate = _sessionGates.GetOrAdd(intent.SessionId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var entry = _sessions[intent.SessionId];
            if (entry.Faulted)
                throw new InvalidOperationException("Railway session is faulted after an incomplete durable operation.");

            var preview = entry.Session.Preview(intent);
            if (preview.Status == RailwayCommandAdmissionStatus.ExactRetry)
                return entry.Session.TryAdvance(intent, trustedAudience);
            if (preview.Status != RailwayCommandAdmissionStatus.Accepted)
                return new RailwaySessionCommandResult(preview.Status, null);

            // Once this durable command record exists, cancellation cannot interrupt
            // the operation between the append, Physics advance, and observation flush.
            await entry.Journal.AppendAcceptedIntentAsync(
                entry.Session.Scenario, intent, trustedAudience, CancellationToken.None).ConfigureAwait(false);
            try
            {
                var result = entry.Session.TryAdvance(intent, trustedAudience);
                if (result.Status != RailwayCommandAdmissionStatus.Accepted || result.Observation is null)
                    throw new InvalidOperationException("A durably admitted railway command did not produce its Physics observation.");

                await entry.Journal.AppendObservationAsync(result.Observation, CancellationToken.None)
                    .ConfigureAwait(false);
                return result;
            }
            catch
            {
                entry.Faulted = true;
                throw;
            }
        }
        finally { gate.Release(); }
    }

    public string GetJournalPath(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)))
            .ToLowerInvariant();
        return Path.Combine(_sessionDirectory, digest + ".jsonl");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var entry in _sessions.Values)
            await entry.Journal.DisposeAsync().ConfigureAwait(false);
        _sessions.Clear();
    }

    private async ValueTask<SessionEntry> OpenRestoredEntryAsync(
        string journalPath,
        string sessionId,
        CancellationToken cancellationToken)
    {
        // Recovery and writer acquisition are separate filesystem operations. Compare
        // the recovered command count after acquiring the exclusive writer; if another
        // process committed in the gap, discard the stale in-memory state and replay again.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RailwaySessionJournal? journal = null;
            try
            {
                var session = await RailwaySessionRecovery.RestoreAsync(
                    journalPath, sessionId, cancellationToken: cancellationToken).ConfigureAwait(false);
                journal = await RailwaySessionJournal.OpenAsync(journalPath, cancellationToken)
                    .ConfigureAwait(false);
                var records = journal.Snapshot();
                var commandCount = records.LongCount(
                    record => record.Event == RailwaySessionJournalEvent.CommandAccepted);
                var observationCount = records.LongCount(
                    record => record.Event == RailwaySessionJournalEvent.ObservationProduced);
                if (commandCount == session.LastAcceptedCommandSequence &&
                    observationCount == commandCount && records.Count == commandCount * 2)
                    return new SessionEntry(session, journal);

                await journal.DisposeAsync().ConfigureAwait(false);
                journal = null;
            }
            catch (IOException) when (attempt < 4)
            {
                if (journal is not null)
                    await journal.DisposeAsync().ConfigureAwait(false);
            }

            if (attempt < 4)
                await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), cancellationToken)
                    .ConfigureAwait(false);
        }

        throw new IOException("Could not acquire a stable exclusive writer for the railway session journal.");
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class SessionEntry(
        RailwaySimulationSession session,
        RailwaySessionJournal journal)
    {
        public RailwaySimulationSession Session { get; } = session;
        public RailwaySessionJournal Journal { get; } = journal;
        public bool Faulted { get; set; }
    }
}
