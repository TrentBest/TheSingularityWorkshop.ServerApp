using ServerApp.Core;
using ServerApp.ExecutionHost;
using ServerApp.FileStore;

namespace ServerApp.DataWarehouse;

/// <summary>
/// Host-registered in-process role for the durable bot-build registry.
/// The file store is authoritative; DataWarehouse is reconstructed as the hot lookup catalogue.
/// </summary>
public sealed class BotBuildRegistryRoleComponentFactory : IServerRoleHostedComponentFactory
{
    public const string DefaultRoleId = "serverapp.bot-build-registry";

    private readonly string _directoryPath;
    private readonly int _capacity;
    private readonly int _pageSize;
    private readonly int _maximumInFlight;

    public BotBuildRegistryRoleComponentFactory(
        string directoryPath,
        int capacity,
        int pageSize = 4096,
        int maximumInFlight = 16)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
        if (maximumInFlight <= 0) throw new ArgumentOutOfRangeException(nameof(maximumInFlight));

        _directoryPath = Path.GetFullPath(directoryPath);
        _capacity = capacity;
        _pageSize = pageSize;
        _maximumInFlight = maximumInFlight;
    }

    public string RoleId => DefaultRoleId;

    public IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(context.Manifest.RoleId, RoleId, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"Factory '{RoleId}' cannot create a component for role '{context.Manifest.RoleId}'.");

        return new BotBuildRegistryRoleComponent(
            _directoryPath, _capacity, _pageSize, _maximumInFlight);
    }
}

/// <summary>
/// A bounded hosted-role facade over the durable bot-build registry.
/// The host supplies its storage directory and capacity policy; client manifests cannot select them.
/// </summary>
public sealed class BotBuildRegistryRoleComponent :
    IServerRoleHostedComponent,
    IServerRoleHostedComponentHealthProvider,
    IServerRoleHostedWorkComponent
{
    private readonly string _directoryPath;
    private readonly int _capacity;
    private readonly int _pageSize;
    private readonly ServerRoleHostedWorkAdmission _admission;
    private DurableBotBuildRegistry? _registry;
    private int _startAttempted;
    private int _stopped;

    internal BotBuildRegistryRoleComponent(
        string directoryPath,
        int capacity,
        int pageSize,
        int maximumInFlight)
    {
        _directoryPath = directoryPath;
        _capacity = capacity;
        _pageSize = pageSize;
        _admission = new ServerRoleHostedWorkAdmission(maximumInFlight);
    }

    public async ValueTask StartAsync(
        ServerRoleHostedComponentContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(context.Manifest.RoleId,
                BotBuildRegistryRoleComponentFactory.DefaultRoleId, StringComparison.Ordinal))
            throw new InvalidOperationException("The bot-build registry component received the wrong role manifest.");
        if (Interlocked.Exchange(ref _startAttempted, 1) != 0)
            throw new InvalidOperationException("The bot-build registry component can only be started once.");
        if (Volatile.Read(ref _stopped) != 0)
            throw new ObjectDisposedException(nameof(BotBuildRegistryRoleComponent));

        var store = new FileBotBuildRegistryStore(_directoryPath);
        var registry = await DurableBotBuildRegistry.OpenAsync(
            store, _capacity, _pageSize, cancellationToken).ConfigureAwait(false);
        if (Volatile.Read(ref _stopped) != 0)
        {
            registry.Dispose();
            throw new ObjectDisposedException(nameof(BotBuildRegistryRoleComponent));
        }

        Volatile.Write(ref _registry, registry);
    }

    public ValueTask WaitForReadyAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = GetRegistry().Revision;
        return ValueTask.CompletedTask;
    }

    public ValueTask<ServerRoleHostedComponentHealth> GetHealthAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var registry = Volatile.Read(ref _registry);
        if (registry is null || Volatile.Read(ref _stopped) != 0)
            return ValueTask.FromResult(new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unhealthy,
                "The durable bot-build registry is not running."));

        try
        {
            return ValueTask.FromResult(new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Healthy,
                $"The in-memory DataWarehouse catalogue is available at revision {registry.Revision}; backing-store health is observed through operation results, not this probe."));
        }
        catch (ObjectDisposedException)
        {
            return ValueTask.FromResult(new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unhealthy,
                "The durable bot-build registry has been disposed."));
        }
    }

    public ServerRoleHostedWorkSnapshot GetWorkSnapshot() => _admission.GetSnapshot();

    public async ValueTask<RegisteredBotBuild?> FindBuildAsync(
        string botIdentityId,
        string buildId,
        CancellationToken cancellationToken = default)
    {
        using var lease = AcquireWorkLease();
        return await GetRegistry().FindBuildAsync(
            botIdentityId, buildId, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<BotBuildRegistryMutationResult> RegisterBuildAsync(
        BotBuildReference build,
        BotBuildEligibilityStatus eligibility,
        CancellationToken cancellationToken = default)
    {
        using var lease = AcquireWorkLease();
        return await GetRegistry().RegisterAsync(build, eligibility, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<BotBuildRegistryMutationResult> SetEligibilityAsync(
        string botIdentityId,
        string buildId,
        BotBuildEligibilityStatus eligibility,
        CancellationToken cancellationToken = default)
    {
        using var lease = AcquireWorkLease();
        return await GetRegistry().SetEligibilityAsync(
            botIdentityId, buildId, eligibility, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask CloseAdmissionAndDrainAsync(CancellationToken cancellationToken) =>
        _admission.CloseAdmissionAndDrainAsync(cancellationToken);

    public ValueTask DrainAsync(CancellationToken cancellationToken) =>
        CloseAdmissionAndDrainAsync(cancellationToken);

    public async ValueTask StopAsync(CancellationToken cancellationToken)
    {
        await CloseAdmissionAndDrainAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Exchange(ref _stopped, 1);
        Interlocked.Exchange(ref _registry, null)?.Dispose();
    }

    public async ValueTask DisposeAsync() =>
        await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private ServerRoleHostedWorkAdmission.WorkLease AcquireWorkLease()
    {
        if (Volatile.Read(ref _stopped) != 0)
            throw new InvalidOperationException("The bot-build registry role is stopped.");
        if (!_admission.TryAcquire(out var lease) || lease is null)
            throw new InvalidOperationException("The bot-build registry role is not accepting new work.");
        return lease;
    }

    private DurableBotBuildRegistry GetRegistry() =>
        Volatile.Read(ref _registry)
        ?? throw new InvalidOperationException("The bot-build registry role has not reported readiness.");
}
