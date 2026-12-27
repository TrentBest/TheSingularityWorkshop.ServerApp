namespace ServerApp.FileStore;

public enum AggregateCompactionStatus
{
    Committed,
    OutcomeUnknown
}

/// <summary>Result of switching the active aggregate generation.</summary>
public sealed record AggregateCompactionResult(
    AggregateCompactionStatus Status,
    long Generation,
    long RetentionEpoch);

internal enum AggregateGenerationInstallPoint
{
    CheckpointTempCreated,
    CheckpointFlushed,
    JournalTempCreated,
    JournalFlushed,
    CheckpointInstalled,
    JournalInstalled,
    ManifestTempCreated,
    ManifestFlushed,
    CandidateValidated,
    ManifestReplaced
}
