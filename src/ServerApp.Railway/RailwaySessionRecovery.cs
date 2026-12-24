using ServerApp.Core;

namespace ServerApp.Railway;

/// <summary>
/// Reconstructs a complete session by replaying the durable ordered intent stream
/// through the exact pinned Physics solver and comparing every regenerated envelope.
/// Any missing pair, identity mismatch, or digest divergence fails closed.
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

        await using var journal = await RailwaySessionJournal.OpenAsync(journalPath, cancellationToken)
            .ConfigureAwait(false);
        var records = journal.Snapshot();
        if ((records.Count & 1) != 0)
            throw new InvalidDataException("Railway journal ends with an accepted command lacking its Physics observation.");

        var session = new RailwaySimulationSession(start, physics);
        for (var index = 0; index < records.Count; index += 2)
        {
            var commandRecord = records[index];
            var observationRecord = records[index + 1];
            var intent = commandRecord.Intent;
            var expectedObservation = observationRecord.Observation;
            if (commandRecord.Event != RailwaySessionJournalEvent.CommandAccepted ||
                observationRecord.Event != RailwaySessionJournalEvent.ObservationProduced ||
                intent is null || expectedObservation is null)
                throw new InvalidDataException("Railway journal command/observation records are not paired in order.");

            if (commandRecord.SessionId != sessionId || observationRecord.SessionId != sessionId ||
                commandRecord.Scenario != start.Scenario || observationRecord.Scenario != start.Scenario ||
                expectedObservation.AcceptedCommandSequence != intent.Sequence)
                throw new InvalidDataException("Railway journal record identity does not match its session-start seed.");

            var replayed = session.TryAdvance(intent, expectedObservation.Audience);
            if (replayed.Status != RailwayCommandAdmissionStatus.Accepted ||
                replayed.Observation != expectedObservation)
                throw new InvalidDataException(
                    $"Railway replay diverged at command sequence {intent.Sequence}.");
        }

        return session;
    }
}
