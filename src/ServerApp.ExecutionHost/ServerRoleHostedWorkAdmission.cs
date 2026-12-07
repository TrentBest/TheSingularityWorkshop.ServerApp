namespace ServerApp.ExecutionHost;

/// <summary>A point-in-time view of bounded hosted-work admission.</summary>
public sealed record ServerRoleHostedWorkSnapshot(
    bool AdmissionOpen,
    int InFlight,
    long Accepted,
    long Rejected);

/// <summary>
/// Optional component capability used by the host lifecycle adapter to close admission and
/// wait for already-admitted work before invoking the component's own drain operation.
/// </summary>
public interface IServerRoleHostedWorkComponent
{
    /// <summary>Returns a thread-safe point-in-time view of this component's admission gate.</summary>
    ServerRoleHostedWorkSnapshot GetWorkSnapshot();

    ValueTask CloseAdmissionAndDrainAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Thread-safe, bounded admission gate for work owned by one hosted component instance.
/// A lease represents one admitted operation and must be disposed when that operation ends.
/// Closing admission is irreversible for this gate; a timed-out drain can be retried after
/// outstanding leases are released.
/// </summary>
public sealed class ServerRoleHostedWorkAdmission
{
    private readonly object _sync = new();
    private readonly int _maximumInFlight;
    private bool _admissionOpen = true;
    private int _inFlight;
    private long _accepted;
    private long _rejected;
    private TaskCompletionSource _idle = CreateCompletedSignal();

    public ServerRoleHostedWorkAdmission(int maximumInFlight)
    {
        if (maximumInFlight <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumInFlight));
        _maximumInFlight = maximumInFlight;
    }

    /// <summary>Attempts to admit one operation without waiting for capacity.</summary>
    public bool TryAcquire(out WorkLease? lease)
    {
        lock (_sync)
        {
            if (!_admissionOpen || _inFlight >= _maximumInFlight)
            {
                _rejected++;
                lease = null;
                return false;
            }

            if (_inFlight == 0)
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            _inFlight++;
            _accepted++;
            lease = new WorkLease(this);
            return true;
        }
    }

    /// <summary>Returns counters and current admission state from one synchronized snapshot.</summary>
    public ServerRoleHostedWorkSnapshot GetSnapshot()
    {
        lock (_sync)
            return new ServerRoleHostedWorkSnapshot(_admissionOpen, _inFlight, _accepted, _rejected);
    }

    /// <summary>
    /// Permanently closes admission and waits for all previously admitted work to release
    /// its lease. Cancellation stops this wait but does not reopen admission.
    /// </summary>
    public async ValueTask CloseAdmissionAndDrainAsync(CancellationToken cancellationToken = default)
    {
        Task idle;
        lock (_sync)
        {
            _admissionOpen = false;
            idle = _inFlight == 0 ? Task.CompletedTask : _idle.Task;
        }

        await idle.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private void Release()
    {
        TaskCompletionSource? becameIdle = null;
        lock (_sync)
        {
            if (_inFlight <= 0)
                throw new InvalidOperationException("Hosted-work admission lease accounting is unbalanced.");

            _inFlight--;
            if (_inFlight == 0)
                becameIdle = _idle;
        }

        becameIdle?.TrySetResult();
    }

    private static TaskCompletionSource CreateCompletedSignal()
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.SetResult();
        return signal;
    }

    /// <summary>An idempotent ownership token for one admitted operation.</summary>
    public sealed class WorkLease : IDisposable
    {
        private ServerRoleHostedWorkAdmission? _owner;

        internal WorkLease(ServerRoleHostedWorkAdmission owner) => _owner = owner;

        public void Dispose() =>
            Interlocked.Exchange(ref _owner, null)?.Release();
    }
}
