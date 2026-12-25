using ServerApp.Core;

namespace ServerApp.Railway;

/// <summary>
/// Reconstructs a session by replaying durable intents through the exact pinned Physics solver.
/// Completed observations are digest-checked; one final accepted intent may be completed using
/// its persisted trusted audience. Any other missing pair or divergence fails closed.
/// </summary>
public static class RailwaySessionRecovery
{
    public static async ValueTask<RailwaySimulationSession> RestoreAsync(
        string journalPath,
        string sessionId,
        HoElectricTrainPhysicsAdapter? physics = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var start = await RailwaySessionStartStore.LoadAsync(journalPath, cancellationToken)
            .ConfigureAwait(false);
        if (!string.Equals(start.SessionId, sessionId, StringComparison.Ordinal))
            throw new InvalidDataException("Requested session does not match the persisted session-start identity.");
        if (!string.Equals(start.PhysicsSourceRevision, HoElectricTrainPhysicsAdapter.PhysicsSourceRevision,
                StringComparison.Ordinal))
            throw new InvalidDataException("Pinned Physics source revision differs from the recovery runtime.");

        // Keep the exclusive single-writer journal open throughout replay and any pending
        // completion. A second host cannot append between our snapshot and repair.
        await using var journal = await RailwaySessionJournal.OpenAsync(journalPath, cancellationToken)
            .ConfigureAwait(false);
        var records = journal.Snapshot();
        var session = new RailwaySimulationSession(start, physics);
        var pairedRecordCount = records.Count - (records.Count & 1);

        for (var index = 0; index < pairedRecordCount; index += 2)
        {
            var commandRecord = records[index];
            var observationRecord = records[index + 1];
            var intent = commandRecord.Intent;
            var expectedObservation = observationRecord.Observation;
            if (commandRecord.Event != RailwaySessionJournalEvent.CommandAccepted ||
                observationRecord.Event != RailwaySessionJournalEvent.ObservationProduced ||
                intent is null || expectedObservation is null ||
                commandRecord.Audience is null || !Enum.IsDefined(commandRecord.Audience.Value))
                throw new InvalidDataException("Railway journal command/observation records are not paired in order.");

            if (commandRecord.SessionId != sessionId || observationRecord.SessionId != sessionId ||
                commandRecord.Scenario != start.Scenario || observationRecord.Scenario != start.Scenario ||
                expectedObservation.AcceptedCommandSequence != intent.Sequence ||
                expectedObservation.Audience != commandRecord.Audience.Value)
                throw new InvalidDataException("Railway journal record identity or trusted audience does not match its session-start seed.");

            var replayed = session.TryAdvance(intent, commandRecord.Audience.Value);
            if (replayed.Status != RailwayCommandAdmissionStatus.Accepted ||
                replayed.Observation != expectedObservation)
                throw new InvalidDataException(
                    $"Railway replay diverged at command sequence {intent.Sequence}.");
        }

        // A crash after the accepted-intent durability barrier leaves exactly one
        // unmatched final command. Replaying from the immutable seed reconstructs the
        // same pre-command Physics state even if the prior process advanced only in RAM.
        if ((records.Count & 1) != 0)
        {
            var pending = records[^1];
            var intent = pending.Intent;
            if (pending.Event != RailwaySessionJournalEvent.CommandAccepted ||
                pending.SessionId != sessionId || pending.Scenario != start.Scenario ||
                intent is null || pending.Audience is null ||
                !Enum.IsDefined(pending.Audience.Value) ||
                intent.Sequence != session.LastAcceptedCommandSequence + 1)
                throw new InvalidDataException("Railway journal has an invalid unmatched final command.");

            var completed = session.TryAdvance(intent, pending.Audience.Value);
            if (completed.Status != RailwayCommandAdmissionStatus.Accepted ||
                completed.Observation is null)
                throw new InvalidDataException("Pending railway command could not be deterministically completed.");

            await journal.AppendObservationAsync(completed.Observation, CancellationToken.None)
                .ConfigureAwait(false);
        }

        return session;
    }
}
