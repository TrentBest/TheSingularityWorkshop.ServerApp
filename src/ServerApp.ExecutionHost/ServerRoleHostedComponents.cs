using System.Collections.Concurrent;
using ServerApp.Core;
using TheSingularityWorkshop.FSM_COS;

namespace ServerApp.ExecutionHost;

/// <summary>Context supplied only to a host-registered, precompiled role component.</summary>
public sealed record ServerRoleHostedComponentContext(
    ServerRoleManifest Manifest,
    RuntimeAssembly RuntimeAssembly);

/// <summary>
/// A trusted, precompiled component that runs inside the ServerApp process.
/// Implementations must provide explicit readiness, bounded drain, and idempotent stop semantics.
/// </summary>
public interface IServerRoleHostedComponent : IAsyncDisposable
{
    ValueTask StartAsync(ServerRoleHostedComponentContext context, CancellationToken cancellationToken);
    ValueTask WaitForReadyAsync(CancellationToken cancellationToken);
    ValueTask DrainAsync(CancellationToken cancellationToken);
    ValueTask StopAsync(CancellationToken cancellationToken);
}

/// <summary>Health is an observation of component behavior, separate from readiness and workflow outcome.</summary>
public enum ServerRoleHostedComponentHealthStatus
{
    Unknown,
    Healthy,
    Degraded,
    Unhealthy
}

/// <summary>A component-reported health observation; it does not change lifecycle state.</summary>
public sealed record ServerRoleHostedComponentHealth(
    ServerRoleHostedComponentHealthStatus Status,
    string Detail);

/// <summary>Optional health surface for hosted components that can report ongoing health.</summary>
public interface IServerRoleHostedComponentHealthProvider
{
    ValueTask<ServerRoleHostedComponentHealth> GetHealthAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Optional lifetime signal for hosted work that has a natural completion task.
/// Completion before the host confirms StopAsync is an unexpected component exit.
/// This is an in-process task observation, not OS process supervision.
/// </summary>
public interface IServerRoleHostedComponentLifetime
{
    Task Completion { get; }
}

public enum ServerRoleHostedComponentCompletionStatus
{
    Running,
    ExitedUnexpectedly,
    FaultedUnexpectedly,
    CancelledUnexpectedly,
    Stopped
}

/// <summary>Bounded completion snapshot; exception messages and stack traces are never retained.</summary>
public sealed record ServerRoleHostedComponentCompletionSnapshot(
    ServerRoleHostedComponentCompletionStatus Status,
    string? ExceptionType = null,
    int? HResult = null);

/// <summary>Optional adapter surface for querying a hosted component's natural completion task.</summary>
public interface IServerRoleHostedComponentCompletionAdapter : IServerRoleRuntimeAdapter
{
    ServerRoleHostedComponentCompletionSnapshot? GetCompletionSnapshot(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly);
}

/// <summary>One bounded, unexpected natural-completion notification from an in-process hosted component.</summary>
public sealed record ServerRoleHostedComponentCompletionNotification(
    string InstanceId,
    ulong RuntimeId,
    ServerRoleHostedComponentCompletionSnapshot Snapshot);

/// <summary>Optional event surface for proactive hosted-component completion observations.</summary>
public interface IServerRoleHostedComponentCompletionNotificationAdapter : IServerRoleRuntimeAdapter
{
    event Action<ServerRoleHostedComponentCompletionNotification>? CompletionObserved;
}

/// <summary>Host-owned allowlist entry; factories must never be selected from client manifest data.</summary>
public interface IServerRoleHostedComponentFactory
{
    string RoleId { get; }
    IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context);
}

/// <summary>
/// Supervised in-process implementation of one ServerApp role adapter.
/// It starts only one pre-registered component factory; it never launches shells, scripts,
/// arbitrary executable paths, or assemblies from downloaded artifact bytes.
/// </summary>
public sealed class InProcessServerRoleRuntimeAdapter : IServerRoleLifecycleAdapter, IServerRoleHealthAdapter, IServerRoleWorkAdmissionAdapter, IServerRoleHostedComponentCompletionAdapter, IServerRoleHostedComponentCompletionNotificationAdapter
{
    private readonly IServerRoleHostedComponentFactory _factory;
    private readonly ConcurrentDictionary<string, ActiveComponent> _active = new(StringComparer.Ordinal);
    private readonly TimeSpan _readinessTimeout;
    private readonly TimeSpan _drainTimeout;
    private readonly TimeSpan _stopTimeout;
    private readonly TimeSpan _healthTimeout;

    public InProcessServerRoleRuntimeAdapter(
        IServerRoleHostedComponentFactory factory,
        TimeSpan readinessTimeout,
        TimeSpan? drainTimeout = null,
        TimeSpan? stopTimeout = null,
        TimeSpan? healthTimeout = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        if (string.IsNullOrWhiteSpace(factory.RoleId))
            throw new ArgumentException("The hosted component factory must declare a non-empty RoleId.", nameof(factory));
        _readinessTimeout = ValidateTimeout(readinessTimeout, nameof(readinessTimeout));
        _drainTimeout = ValidateTimeout(drainTimeout ?? TimeSpan.FromSeconds(30), nameof(drainTimeout));
        _stopTimeout = ValidateTimeout(stopTimeout ?? TimeSpan.FromSeconds(30), nameof(stopTimeout));
        _healthTimeout = ValidateTimeout(healthTimeout ?? TimeSpan.FromSeconds(5), nameof(healthTimeout));
    }

    public string RoleId => _factory.RoleId;

    public event Action<ServerRoleHostedComponentCompletionNotification>? CompletionObserved;

    private void PublishCompletion(ServerRoleHostedComponentCompletionNotification notification)
    {
        var handlers = CompletionObserved;
        if (handlers is null)
            return;

        foreach (Action<ServerRoleHostedComponentCompletionNotification> handler in handlers.GetInvocationList())
        {
            try { handler(notification); }
            catch { /* Notification consumers must not affect component lifetime or cleanup. */ }
        }
    }

    public async ValueTask<RoleStartResult> StartAsync(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly,
        CancellationToken cancellationToken)
    {
        ValidateLifecycleArguments(manifest, assembly);

        var context = new ServerRoleHostedComponentContext(manifest, assembly);
        var component = _factory.Create(context)
            ?? throw new InvalidOperationException($"Hosted component factory '{RoleId}' returned null.");
        var active = new ActiveComponent(component);
        if (!_active.TryAdd(manifest.InstanceId, active))
        {
            await component.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"Hosted component instance '{manifest.InstanceId}' is already active.");
        }

        try
        {
            if (component is IServerRoleHostedComponentLifetime lifetime)
            {
                var completion = lifetime.Completion
                    ?? throw new InvalidOperationException($"Hosted component '{RoleId}' returned a null completion task.");
                active.SetCompletionTask(completion);
                _ = completion.ContinueWith(
                    task =>
                    {
                        var notification = active.TryCreateUnexpectedCompletionNotification(
                            manifest.InstanceId, assembly.RuntimeId, task);
                        if (notification is not null)
                            PublishCompletion(notification);
                        if (task.IsFaulted)
                            _ = task.Exception;
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }

            await component.StartAsync(context, cancellationToken).ConfigureAwait(false);
            using var readiness = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readiness.CancelAfter(_readinessTimeout);
            try
            {
                await component.WaitForReadyAsync(readiness.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Hosted component '{RoleId}' did not report readiness within {_readinessTimeout}.");
            }

            return new RoleStartResult(true, $"Precompiled hosted component '{RoleId}' reported readiness.");
        }
        catch (Exception startException)
        {
            try
            {
                await CleanupFailedStartAsync(manifest.InstanceId, assembly.RuntimeId, active).ConfigureAwait(false);
            }
            catch (Exception cleanupException)
            {
                throw new InvalidOperationException(
                    $"Hosted component '{RoleId}' failed to start and cleanup remains pending: {ServerRoleDiagnostic.Describe("start", startException)}; {ServerRoleDiagnostic.Describe("cleanup", cleanupException)}");
            }

            if (startException is OperationCanceledException && cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(cancellationToken);
            throw new InvalidOperationException(ServerRoleDiagnostic.Describe("component-start", startException));
        }
    }

    /// <summary>
    /// Observes component health without changing readiness, workflow outcome, or lifecycle state.
    /// Components without a health provider report Unknown; missing/stopped instances report Unhealthy.
    /// </summary>
    public async ValueTask<ServerRoleHostedComponentHealth> GetHealthAsync(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly,
        CancellationToken cancellationToken)
    {
        ValidateLifecycleArguments(manifest, assembly);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_active.TryGetValue(manifest.InstanceId, out var active))
            return new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unhealthy,
                "No active hosted component exists for this instance.");

        await active.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (active.StopConfirmed || active.Disposed)
                return new ServerRoleHostedComponentHealth(
                    ServerRoleHostedComponentHealthStatus.Unhealthy,
                    "The hosted component has stopped.");

            if (active.Component is not IServerRoleHostedComponentHealthProvider provider)
                return new ServerRoleHostedComponentHealth(
                    ServerRoleHostedComponentHealthStatus.Unknown,
                    "The hosted component does not expose a health provider.");

            try
            {
                using var deadline = CreateDeadline(cancellationToken, _healthTimeout);
                var health = await provider.GetHealthAsync(deadline.Token).ConfigureAwait(false);
                if (health is null || !Enum.IsDefined(health.Status) || string.IsNullOrWhiteSpace(health.Detail))
                    return new ServerRoleHostedComponentHealth(
                        ServerRoleHostedComponentHealthStatus.Unhealthy,
                        "The hosted component returned an invalid health observation.");

                return health;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return new ServerRoleHostedComponentHealth(
                    ServerRoleHostedComponentHealthStatus.Unhealthy,
                    $"Hosted component health observation timed out after {_healthTimeout}.");
            }
            catch (Exception exception)
            {
                return new ServerRoleHostedComponentHealth(
                    ServerRoleHostedComponentHealthStatus.Unhealthy,
                    $"Hosted component health observation failed: {ServerRoleDiagnostic.Describe("health", exception)}");
            }
        }
        finally
        {
            active.Gate.Release();
        }
    }

    /// <summary>Returns the active component's bounded-work counters without taking its lifecycle gate.</summary>
    public ServerRoleHostedWorkSnapshot? GetWorkSnapshot(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly)
    {
        ValidateLifecycleArguments(manifest, assembly);
        if (!_active.TryGetValue(manifest.InstanceId, out var active) || active.StopConfirmed || active.Disposed)
            return null;

        return active.Component is IServerRoleHostedWorkComponent workComponent
            ? workComponent.GetWorkSnapshot()
            : null;
    }

    /// <summary>
    /// Returns the optional natural-completion state without changing role readiness or lifecycle.
    /// Components that do not expose a lifetime task return null.
    /// </summary>
    public ServerRoleHostedComponentCompletionSnapshot? GetCompletionSnapshot(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly)
    {
        ValidateLifecycleArguments(manifest, assembly);
        if (!_active.TryGetValue(manifest.InstanceId, out var active) || active.StopConfirmed || active.Disposed)
            return new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.Stopped);

        var completion = active.CompletionTask;
        if (completion is null)
            return null;
        if (!completion.IsCompleted)
            return new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.Running);
        if (completion.IsCanceled)
            return new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.CancelledUnexpectedly);
        if (completion.IsFaulted)
        {
            var exception = completion.Exception?.GetBaseException();
            return new ServerRoleHostedComponentCompletionSnapshot(
                ServerRoleHostedComponentCompletionStatus.FaultedUnexpectedly,
                exception?.GetType().Name,
                exception?.HResult);
        }

        return new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.ExitedUnexpectedly);
    }

    public async ValueTask<RoleLifecycleResult> DrainAsync(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly,
        CancellationToken cancellationToken)
    {
        ValidateLifecycleArguments(manifest, assembly);
        if (!_active.TryGetValue(manifest.InstanceId, out var active))
            return new RoleLifecycleResult(true, "No active hosted component remains for this instance.");

        await active.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (active.StopConfirmed || active.Drained)
                return new RoleLifecycleResult(true, "Hosted component is already drained or stopped.");

            using var deadline = CreateDeadline(cancellationToken, _drainTimeout);
            try
            {
                await DrainComponentAsync(active.Component, deadline.Token).ConfigureAwait(false);
                active.Drained = true;
                return new RoleLifecycleResult(true, "Hosted component drained.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return new RoleLifecycleResult(false, $"Hosted component drain timed out after {_drainTimeout}.", "drain-timeout");
            }
            catch (Exception exception)
            {
                return new RoleLifecycleResult(false,
                    $"Hosted component drain failed: {ServerRoleDiagnostic.Describe("drain", exception)}", "drain-failed");
            }
        }
        finally
        {
            active.Gate.Release();
        }
    }

    public async ValueTask<RoleLifecycleResult> StopAsync(
        ServerRoleManifest manifest,
        RuntimeAssembly assembly,
        CancellationToken cancellationToken)
    {
        ValidateLifecycleArguments(manifest, assembly);
        if (!_active.TryGetValue(manifest.InstanceId, out var active))
            return new RoleLifecycleResult(true, "No active hosted component remains for this instance.");

        await active.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ServerRoleHostedComponentCompletionNotification? completionNotification = null;
        try
        {
            if (!active.StopConfirmed)
            {
                if (!active.Drained)
                {
                    using var drainDeadline = CreateDeadline(cancellationToken, _drainTimeout);
                    try
                    {
                        await DrainComponentAsync(active.Component, drainDeadline.Token).ConfigureAwait(false);
                        active.Drained = true;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException)
                    {
                        return new RoleLifecycleResult(false, $"Hosted component drain before stop timed out after {_drainTimeout}.", "drain-before-stop-timeout");
                    }
                    catch (Exception exception)
                    {
                        return new RoleLifecycleResult(false,
                            $"Hosted component drain before stop failed: {ServerRoleDiagnostic.Describe("drain-before-stop", exception)}", "drain-before-stop-failed");
                    }
                }

                using var stopDeadline = CreateDeadline(cancellationToken, _stopTimeout);
                try
                {
                    await active.Component.StopAsync(stopDeadline.Token).ConfigureAwait(false);
                    completionNotification = active.ConfirmStop(
                        manifest.InstanceId, assembly.RuntimeId);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return new RoleLifecycleResult(false, $"Hosted component stop timed out after {_stopTimeout}.", "stop-timeout");
                }
                catch (Exception exception)
                {
                    return new RoleLifecycleResult(false,
                        $"Hosted component stop failed: {ServerRoleDiagnostic.Describe("stop", exception)}", "stop-failed");
                }
            }

            try
            {
                await active.Component.DisposeAsync().ConfigureAwait(false);
                active.Disposed = true;
                RemoveActive(manifest.InstanceId, active);
                return new RoleLifecycleResult(true, "Hosted component stopped and disposed.");
            }
            catch (Exception exception)
            {
                return new RoleLifecycleResult(false,
                    $"Hosted component stopped but disposal cleanup failed: {ServerRoleDiagnostic.Describe("dispose", exception)}", "dispose-failed");
            }
        }
        finally
        {
            active.Gate.Release();
            if (completionNotification is not null)
                PublishCompletion(completionNotification);
        }
    }

    private static async ValueTask DrainComponentAsync(
        IServerRoleHostedComponent component,
        CancellationToken cancellationToken)
    {
        if (component is IServerRoleHostedWorkComponent workComponent)
            await workComponent.CloseAdmissionAndDrainAsync(cancellationToken).ConfigureAwait(false);

        await component.DrainAsync(cancellationToken).ConfigureAwait(false);
    }

    private void ValidateLifecycleArguments(ServerRoleManifest manifest, RuntimeAssembly assembly)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(assembly);
        if (!string.Equals(manifest.RoleId, RoleId, StringComparison.Ordinal))
            throw new InvalidOperationException($"Adapter '{RoleId}' cannot operate on role '{manifest.RoleId}'.");
    }

    private async ValueTask CleanupFailedStartAsync(
        string instanceId, ulong runtimeId, ActiveComponent active)
    {
        ServerRoleHostedComponentCompletionNotification? completionNotification = null;
        await active.Gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (!active.StopConfirmed)
            {
                using var stopDeadline = CreateDeadline(CancellationToken.None, _stopTimeout);
                await active.Component.StopAsync(stopDeadline.Token).ConfigureAwait(false);
                completionNotification = active.ConfirmStop(instanceId, runtimeId);
            }

            if (!active.Disposed)
            {
                await active.Component.DisposeAsync().ConfigureAwait(false);
                active.Disposed = true;
            }

            RemoveActive(instanceId, active);
        }
        finally
        {
            active.Gate.Release();
            if (completionNotification is not null)
                PublishCompletion(completionNotification);
        }
    }

    private void RemoveActive(string instanceId, ActiveComponent active)
    {
        ((ICollection<KeyValuePair<string, ActiveComponent>>)_active)
            .Remove(new KeyValuePair<string, ActiveComponent>(instanceId, active));
    }

    private static TimeSpan ValidateTimeout(TimeSpan timeout, string parameterName)
    {
        if (timeout <= TimeSpan.Zero || timeout == Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(parameterName);
        return timeout;
    }

    private static CancellationTokenSource CreateDeadline(CancellationToken cancellationToken, TimeSpan timeout)
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        return deadline;
    }

    private sealed class ActiveComponent(IServerRoleHostedComponent component)
    {
        private readonly object _completionGate = new();
        private bool _completionNotificationRaised;

        public IServerRoleHostedComponent Component { get; } = component;
        public Task? CompletionTask { get; private set; }
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public void SetCompletionTask(Task completionTask)
        {
            ArgumentNullException.ThrowIfNull(completionTask);
            if (CompletionTask is not null)
                throw new InvalidOperationException("The hosted component completion task can only be captured once.");
            CompletionTask = completionTask;
        }

        public ServerRoleHostedComponentCompletionNotification? TryCreateUnexpectedCompletionNotification(
            string instanceId, ulong runtimeId, Task completionTask)
        {
            lock (_completionGate)
            {
                if (StopConfirmed || _completionNotificationRaised)
                    return null;
                _completionNotificationRaised = true;
                return CreateNotification(instanceId, runtimeId, completionTask);
            }
        }

        public ServerRoleHostedComponentCompletionNotification? ConfirmStop(
            string instanceId, ulong runtimeId)
        {
            lock (_completionGate)
            {
                ServerRoleHostedComponentCompletionNotification? notification = null;
                if (CompletionTask is { IsCompleted: true } completion && !_completionNotificationRaised)
                {
                    _completionNotificationRaised = true;
                    notification = CreateNotification(instanceId, runtimeId, completion);
                }

                StopConfirmed = true;
                return notification;
            }
        }

        private static ServerRoleHostedComponentCompletionNotification CreateNotification(
            string instanceId, ulong runtimeId, Task completionTask)
        {
            var snapshot = completionTask.IsCanceled
                ? new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.CancelledUnexpectedly)
                : completionTask.IsFaulted
                    ? new ServerRoleHostedComponentCompletionSnapshot(
                        ServerRoleHostedComponentCompletionStatus.FaultedUnexpectedly,
                        completionTask.Exception?.GetBaseException().GetType().Name,
                        completionTask.Exception?.GetBaseException().HResult)
                    : new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.ExitedUnexpectedly);
            return new ServerRoleHostedComponentCompletionNotification(instanceId, runtimeId, snapshot);
        }

        public bool Drained { get; set; }
        public bool StopConfirmed { get; set; }
        public bool Disposed { get; set; }
    }
}
