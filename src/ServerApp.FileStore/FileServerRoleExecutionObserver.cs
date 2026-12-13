using System.Text.Json;
using System.Threading.Channels;
using ServerApp.ExecutionHost;

namespace ServerApp.FileStore;

/// <summary>
/// Buffered, single-writer JSONL journal for ServerApp execution observations.
/// OnObservation is non-blocking; successful enqueue is not a durability receipt.
/// DisposeAsync drains the queue and waits for each accepted record to cross the disk flush barrier.
/// One observer instance must own a journal path at a time.
/// </summary>
public sealed class FileServerRoleExecutionObserver : IServerRoleExecutionObserver, IAsyncDisposable
{
    private const byte LineFeed = 10;

    private readonly string _journalPath;
    private readonly Channel<ServerRoleExecutionObservation> _queue;
    private readonly Task _writer;
    private long _dropped;
    private int _disposed;

    public FileServerRoleExecutionObserver(string journalPath, int capacity = 4096)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalPath);
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        _journalPath = Path.GetFullPath(journalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(_journalPath)!);
        RepairIncompleteTail(_journalPath);
        _queue = Channel.CreateBounded<ServerRoleExecutionObservation>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
        _writer = WriteAsync();
    }

    /// <summary>
    /// Completes when the journal writer stops. A fault indicates that accepted observations
    /// could not all be persisted; callers that need durability evidence should observe this task.
    /// </summary>
    public Task Completion => _writer;

    /// <summary>Number of observations rejected because the bounded queue was full or closed.</summary>
    public long DroppedObservationCount => Interlocked.Read(ref _dropped);

    public void OnObservation(ServerRoleExecutionObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (Volatile.Read(ref _disposed) != 0 || !_queue.Writer.TryWrite(observation))
            Interlocked.Increment(ref _dropped);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _queue.Writer.TryComplete();

        // Every disposer observes the same writer completion (including a writer fault).
        await _writer.ConfigureAwait(false);
    }

    private async Task WriteAsync()
    {
        await using var stream = new FileStream(
            _journalPath, FileMode.Append, FileAccess.Write, FileShare.Read,
            bufferSize: 16 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough);

        await foreach (var observation in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(observation);
            await stream.WriteAsync(payload).ConfigureAwait(false);
            await stream.WriteAsync(new byte[] { LineFeed }).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
        }
    }

    private static void RepairIncompleteTail(string path)
    {
        if (!File.Exists(path))
            return;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (stream.Length == 0)
            return;

        stream.Position = stream.Length - 1;
        if (stream.ReadByte() == LineFeed)
            return;

        var position = stream.Length - 1;
        while (position >= 0)
        {
            stream.Position = position;
            if (stream.ReadByte() == 10)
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
}
