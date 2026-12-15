using System.Collections.Concurrent;
using System.Text.Json;
using ServerApp.Core;
using TheSingularityWorkshop.FSM_COS;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Runs a complete role request through Execution's workflow lifecycle:
/// validate -> FSM_COS compose -> host role activation.
/// Live RuntimeAssembly references remain in host-owned operation state; Execution's bounded
/// JSON workflow context carries only an opaque operation correlation ID.
/// </summary>
/// <summary>Bounded diagnostics for failures delivering host observations to an optional observer.</summary>
public sealed record ServerRoleExecutionObserverHealthSnapshot(
    long FailureCount,
    DateTimeOffset? LastFailureAt);

public sealed class ExecutionComposedProvisioningHost : IAsyncDisposable
{
    private const string OperationIdInput = "serverapp-operation-id";
    private const string ValidateHandler = "serverapp.validate-role";
    private const string ComposeHandler = "serverapp.compose-runtime";
    private const string ActivateHandler = "serverapp.activate-role";

    private readonly ServerRoleRuntimeComposer _composer;
    private readonly IServerRoleExecutionObserver? _observer;
    private readonly IReadOnlyDictionary<string, IServerRoleRuntimeAdapter> _adapters;
    private readonly WorkflowExecutionCoordinator _workflows;
    private readonly ConcurrentDictionary<Guid, OperationState> _operations = new();
    private readonly ConcurrentDictionary<Guid, Guid> _runOperations = new();
    private readonly ConcurrentDictionary<string, Guid> _pendingInstances = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _disposeGate = new(1, 1);
    private bool _workflowsDisposed;
    private bool _disposed;

    public ExecutionComposedProvisioningHost(
        ServerRoleRuntimeComposer composer,
        IEnumerable<IServerRoleRuntimeAdapter> adapters,
        IServerRoleExecutionObserver? observer = null)
    {
        _composer = composer ?? throw new ArgumentNullException(nameof(composer));
        _observer = observer;
        ArgumentNullException.ThrowIfNull(adapters);

        var map = new Dictionary<string, IServerRoleRuntimeAdapter>(StringComparer.Ordinal);
        foreach (var adapter in adapters)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            if (string.IsNullOrWhiteSpace(adapter.RoleId))
                throw new ArgumentException("Every runtime adapter must declare a non-empty RoleId.", nameof(adapters));
            if (!map.TryAdd(adapter.RoleId, adapter))
                throw new ArgumentException($"Duplicate runtime adapter '{adapter.RoleId}'.", nameof(adapters));
        }

        _adapters = map;
        foreach (var notificationAdapter in map.Values.OfType<IServerRoleHostedComponentCompletionNotificationAdapter>())
            notificationAdapter.CompletionObserved += OnHostedComponentCompletionObserved;

        var handlers = new WorkflowHandlerRegistry();
        handlers.Register(ValidateHandler, ValidateAsync);
        handlers.Register(ComposeHandler, ComposeAsync);
        handlers.Register(ActivateHandler, ActivateAsync);
        _workflows = new WorkflowExecutionCoordinator(handlers);
    }

    /// <summary>Accepts a provisioning operation into Execution without executing it.</summary>
    public WorkflowRunSnapshot Submit(ServerRoleManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (string.IsNullOrWhiteSpace(manifest.InstanceId))
            throw new ArgumentException("A non-empty InstanceId is required to correlate provisioning.", nameof(manifest));

        var operationId = Guid.NewGuid();
        if (!_pendingInstances.TryAdd(manifest.InstanceId, operationId))
            throw new InvalidOperationException(
                $"A provisioning workflow for instance '{manifest.InstanceId}' is already accepted or running.");

        var manifestSnapshot = manifest with
        {
            Dependencies = manifest.Dependencies is null
                ? null!
                : Array.AsReadOnly(manifest.Dependencies.ToArray()),
            Resources = manifest.Resources is null ? null! : manifest.Resources with { }
        };
        var state = new OperationState(manifestSnapshot);
        _operations.TryAdd(operationId, state);

        try
        {
            var context = new WorkflowExecutionContext(
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [OperationIdInput] = JsonSerializer.SerializeToElement(operationId)
                });
            var definition = new WorkflowDefinition(
                "serverapp.provision-composed-role",
                $"Compose and provision {manifest.RoleId} ({manifest.InstanceId})",
                WorkflowDefinition.SupportedSchemaVersion,
                new[]
                {
                    new WorkflowStep("validate-role", ValidateHandler),
                    new WorkflowStep("compose-runtime", ComposeHandler),
                    new WorkflowStep("activate-role", ActivateHandler)
                });

            var snapshot = _workflows.Submit(definition, context);
            state.RunId = snapshot.RunId;
            _runOperations.TryAdd(snapshot.RunId, operationId);
            Observe(snapshot.RunId, state, "workflow", "accepted", detail: "Execution accepted the provisioning run.");
            return snapshot;
        }
        catch
        {
            _operations.TryRemove(operationId, out _);
            _pendingInstances.TryRemove(manifest.InstanceId, out _);
            throw;
        }
    }

    /// <summary>Starts one accepted Execution run and returns its authoritative workflow result.</summary>
    public async Task<WorkflowResult> StartAsync(Guid runId, TimeSpan? timeout = null)
    {
        try
        {
            if (TryGetOperation(runId, out var startedState))
                Observe(runId, startedState, "workflow", "started");
            var result = await _workflows.StartAsync(runId, timeout).ConfigureAwait(false);
            if (TryGetOperation(runId, out var completedState))
                Observe(runId, completedState, "workflow", result.Status.ToString().ToLowerInvariant());
            return result;
        }
        catch (Exception exception)
        {
            if (TryGetOperation(runId, out var failedState))
                Observe(runId, failedState, "workflow", "exception", detail: ServerRoleDiagnostic.Describe("workflow-start", exception));
            throw;
        }
        finally
        {
            try
            {
                var snapshot = _workflows.GetSnapshot(runId);
                if (snapshot.Status is WorkflowRunStatus.Succeeded or WorkflowRunStatus.Failed or
                    WorkflowRunStatus.Cancelled or WorkflowRunStatus.TimedOut or WorkflowRunStatus.Invalid)
                {
                    if (snapshot.Status == WorkflowRunStatus.Cancelled &&
                        TryGetOperation(runId, out var state) && state.Result is null)
                        state.Result = Cancelled(state.Manifest, "Execution cancelled the provisioning workflow.");

                    // A successfully activated role still owns this InstanceId. Keep the
                    // reservation until a host lifecycle/stop path explicitly releases it.
                    if (snapshot.Status != WorkflowRunStatus.Succeeded && !HasPendingLifecycle(runId))
                        ReleasePendingInstance(runId);
                }
            }
            catch (KeyNotFoundException)
            {
                // Preserve the original StartAsync exception for an unknown run ID.
            }
        }
    }

    /// <summary>Requests cancellation through Execution; running handlers must cooperate.</summary>
    public bool Cancel(Guid runId)
    {
        var cancelled = _workflows.Cancel(runId);
        if (cancelled && _workflows.GetSnapshot(runId).Status == WorkflowRunStatus.Cancelled)
        {
            if (TryGetOperation(runId, out var state))
            {
                Observe(runId, state, "workflow", "cancelled", detail: "Execution accepted cancellation.");
                if (state.Result is null)
                    state.Result = Cancelled(state.Manifest, "Execution cancelled the accepted provisioning workflow.");
            }
            if (!HasPendingLifecycle(runId))
                ReleasePendingInstance(runId);
        }
        return cancelled;
    }

    public WorkflowRunSnapshot GetSnapshot(Guid runId) => _workflows.GetSnapshot(runId);

    public ProvisioningResult? GetProvisioningResult(Guid runId) =>
        TryGetOperation(runId, out var state) ? state.Result : null;

    public RuntimeAssembly? GetRuntimeAssembly(Guid runId) =>
        TryGetOperation(runId, out var state) ? state.Assembly : null;

    /// <summary>Returns the host-owned lifecycle controller for a successfully activated role.</summary>
    public ServerRoleLifecycleController? GetLifecycleController(Guid runId) =>
        TryGetOperation(runId, out var state) ? state.Lifecycle : null;

    /// <summary>Returns bounded observer-delivery failure metadata without exposing exception messages.</summary>
    public ServerRoleExecutionObserverHealthSnapshot GetObserverDeliveryHealthSnapshot(Guid runId)
    {
        if (!TryGetOperation(runId, out var state))
            throw new KeyNotFoundException($"No provisioning operation exists for run '{runId}'.");

        var failureCount = Interlocked.Read(ref state.ObserverFailureCount);
        var lastFailureTicks = Interlocked.Read(ref state.LastObserverFailureUtcTicks);
        return new ServerRoleExecutionObserverHealthSnapshot(
            failureCount,
            lastFailureTicks == 0
                ? null
                : new DateTimeOffset(lastFailureTicks, TimeSpan.Zero));
    }

    private void OnHostedComponentCompletionObserved(ServerRoleHostedComponentCompletionNotification notification)
    {
        if (!_pendingInstances.TryGetValue(notification.InstanceId, out var operationId) ||
            !_operations.TryGetValue(operationId, out var state) ||
            state.RunId == Guid.Empty)
            return;

        var snapshot = notification.Snapshot;
        var detail = snapshot.ExceptionType is null
            ? null
            : $"{snapshot.ExceptionType}; HRESULT 0x{snapshot.HResult.GetValueOrDefault():X8}";
        Observe(state.RunId, state, "role-completion",
            snapshot.Status.ToString().ToLowerInvariant(), notification.RuntimeId, detail: detail);
    }

    /// <summary>
    /// Queries current role health through the host-registered adapter. Health is an observation,
    /// not a rewrite of readiness, workflow outcome, or lifecycle state.
    /// </summary>
    public async ValueTask<ServerRoleHostedComponentHealth> GetRoleHealthAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetOperation(runId, out var state))
            throw new KeyNotFoundException($"No provisioning operation exists for run '{runId}'.");

        cancellationToken.ThrowIfCancellationRequested();
        var assembly = state.Assembly;
        if (assembly is null || state.Lifecycle?.State == ServerRoleLifecycleState.Stopped)
            return new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unhealthy,
                "The role has no active runtime assembly.");

        var adapter = _adapters[state.Manifest.RoleId];
        if (adapter is not IServerRoleHealthAdapter healthAdapter)
            return new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unknown,
                "The host-registered role adapter does not expose health observations.");

        try
        {
            var health = await healthAdapter.GetHealthAsync(
                state.Manifest, assembly, cancellationToken).ConfigureAwait(false);
            if (health is null || !Enum.IsDefined(health.Status) || string.IsNullOrWhiteSpace(health.Detail))
                health = new ServerRoleHostedComponentHealth(
                    ServerRoleHostedComponentHealthStatus.Unhealthy,
                    "The role adapter returned an invalid health observation.");

            Observe(runId, state, "role-health", health.Status.ToString().ToLowerInvariant(),
                assembly.RuntimeId, detail: health.Detail);
            return health;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var failed = new ServerRoleHostedComponentHealth(
                ServerRoleHostedComponentHealthStatus.Unhealthy,
                $"Role health observation failed: {ServerRoleDiagnostic.Describe("role-health", exception)}");
            Observe(runId, state, "role-health", "unhealthy", assembly.RuntimeId, detail: failed.Detail);
            return failed;
        }
    }

    /// <summary>
    /// Returns a point-in-time bounded-work admission snapshot for an active role. Null means
    /// the role is inactive or its host-registered adapter/component does not expose this capability.
    /// The snapshot is observational and does not change admission or lifecycle state.
    /// </summary>
    public ServerRoleHostedWorkSnapshot? GetRoleWorkSnapshot(Guid runId)
    {
        if (!TryGetOperation(runId, out var state))
            throw new KeyNotFoundException($"No provisioning operation exists for run '{runId}'.");

        var assembly = state.Assembly;
        if (assembly is null || state.Lifecycle?.State == ServerRoleLifecycleState.Stopped)
            return null;

        return _adapters[state.Manifest.RoleId] is IServerRoleWorkAdmissionAdapter workAdapter
            ? workAdapter.GetWorkSnapshot(state.Manifest, assembly)
            : null;
    }

    /// <summary>
    /// Queries the optional natural-completion task for a hosted component. An unexpected
    /// completion is an observation only; it does not rewrite Execution outcome or readiness.
    /// </summary>
    public ServerRoleHostedComponentCompletionSnapshot? GetRoleCompletionSnapshot(Guid runId)
    {
        if (!TryGetOperation(runId, out var state))
            throw new KeyNotFoundException($"No provisioning operation exists for run '{runId}'.");

        var assembly = state.Assembly;
        if (assembly is null || state.Lifecycle?.State == ServerRoleLifecycleState.Stopped)
            return new ServerRoleHostedComponentCompletionSnapshot(ServerRoleHostedComponentCompletionStatus.Stopped);

        return _adapters[state.Manifest.RoleId] is IServerRoleHostedComponentCompletionAdapter completionAdapter
            ? completionAdapter.GetCompletionSnapshot(state.Manifest, assembly)
            : null;
    }

    /// <summary>Stops new work for an active role and waits for its adapter to drain.</summary>
    public async ValueTask DrainRoleAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (!TryGetOperation(runId, out var state) || state.Lifecycle is null)
            throw new InvalidOperationException("The run has no active role with lifecycle support.");

        Observe(runId, state, "role-lifecycle", "drain-started", state.Assembly?.RuntimeId);
        try
        {
            await state.Lifecycle.DrainAsync(cancellationToken).ConfigureAwait(false);
            Observe(runId, state, "role-lifecycle", "drained", state.Assembly?.RuntimeId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(runId, state, "role-lifecycle", "drain-cancelled", state.Assembly?.RuntimeId);
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception)
        {
            var diagnostic = ServerRoleDiagnostic.Describe("drain", exception);
            Observe(runId, state, "role-lifecycle", "drain-failed", state.Assembly?.RuntimeId, detail: diagnostic);
            throw new InvalidOperationException(diagnostic);
        }
    }

    /// <summary>
    /// Stops an active role. The instance reservation and FSM_COS registry entry are retained
    /// until the adapter explicitly confirms stop.
    /// </summary>
    public async ValueTask StopRoleAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (!TryGetOperation(runId, out var state) || state.Lifecycle is null)
            throw new InvalidOperationException("The run has no active role with lifecycle support.");

        Observe(runId, state, "role-lifecycle", "stop-started", state.Assembly?.RuntimeId);
        try
        {
            await state.Lifecycle.StopAsync(cancellationToken).ConfigureAwait(false);
            if (state.Lifecycle.State == ServerRoleLifecycleState.Stopped)
            {
                var runtimeId = state.Assembly?.RuntimeId;
                state.Assembly = null;
                ReleasePendingInstance(runId);
                Observe(runId, state, "role-lifecycle", "stopped", runtimeId);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(runId, state, "role-lifecycle", "stop-cancelled", state.Assembly?.RuntimeId);
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception)
        {
            var diagnostic = ServerRoleDiagnostic.Describe("stop", exception);
            Observe(runId, state, "role-lifecycle", "stop-failed", state.Assembly?.RuntimeId, detail: diagnostic);
            throw new InvalidOperationException(diagnostic);
        }
    }

    private ValueTask ValidateAsync(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = GetOperation(context);
        var errors = ManifestValidator.Validate(state.Manifest);
        if (errors.Count > 0)
        {
            state.Result = new ProvisioningResult(
                state.Manifest.InstanceId,
                state.Manifest.RoleId,
                ServerInstanceState.Failed,
                "Server-role manifest validation failed.",
                errors);
            throw new InvalidOperationException("Server-role manifest validation failed.");
        }

        try
        {
            state.Definition = _composer.ValidateAndResolve(state.Manifest);
            if (!_adapters.ContainsKey(state.Manifest.RoleId))
                throw new InvalidOperationException($"No runtime adapter supports role '{state.Manifest.RoleId}'.");
            return ValueTask.CompletedTask;
        }
        catch (Exception exception)
        {
            state.Result ??= Failed(state.Manifest,
                $"Role composition definition validation failed: {ServerRoleDiagnostic.Describe("validate", exception)}");
            throw new InvalidOperationException(ServerRoleDiagnostic.Describe("validate", exception));
        }
    }

    private ValueTask ComposeAsync(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = GetOperation(context);
        var definition = state.Definition
            ?? throw new InvalidOperationException("Role validation did not produce a composition definition.");

        try
        {
            Observe(context, state, "composition", "started");
            state.Assembly = _composer.Compose(definition);
            foreach (var bundle in state.Assembly.LoadedBundles)
                Observe(context, state, "bundle", "loaded", state.Assembly.RuntimeId, bundle.Id, bundle.Descriptor.Version);
            Observe(context, state, "composition", "succeeded", state.Assembly.RuntimeId);
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(context, state, "composition", "cancelled", state.Assembly?.RuntimeId);
            if (state.Assembly is not null)
                _composer.Forget(state.Assembly.RuntimeId);
            throw;
        }
        catch (Exception exception)
        {
            Observe(context, state, "composition", "failed", state.Assembly?.RuntimeId, detail: ServerRoleDiagnostic.Describe("compose", exception));
            state.Result = Failed(state.Manifest, $"FSM_COS composition failed: {ServerRoleDiagnostic.Describe("compose", exception)}");
            throw new InvalidOperationException(ServerRoleDiagnostic.Describe("compose", exception));
        }
    }

    private async ValueTask ActivateAsync(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        var state = GetOperation(context);
        var assembly = state.Assembly
            ?? throw new InvalidOperationException("FSM_COS composition did not produce a RuntimeAssembly.");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_composer.TrySelect(assembly.RuntimeId))
                throw new InvalidOperationException($"FSM_COS runtime {assembly.RuntimeId} could not be selected by the host registry.");

            var adapter = _adapters[state.Manifest.RoleId];
            if (adapter is IServerRoleLifecycleAdapter lifecycleAdapter)
                state.Lifecycle = new ServerRoleLifecycleController(
                    state.Manifest, assembly, lifecycleAdapter, _composer);
            Observe(context, state, "role-adapter", "invocation-started", assembly.RuntimeId, detail: state.Manifest.RoleId);
            RoleStartResult start;
            try
            {
                start = await adapter.StartAsync(state.Manifest, assembly, cancellationToken).ConfigureAwait(false);
                Observe(context, state, "role-adapter", start.IsReady ? "completed-ready" : "completed-not-ready", assembly.RuntimeId, detail: adapter.RoleId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Observe(context, state, "role-adapter", "cancelled", assembly.RuntimeId, detail: adapter.RoleId);
                throw new OperationCanceledException(cancellationToken);
            }
            catch (Exception exception)
            {
                var diagnostic = ServerRoleDiagnostic.Describe("adapter-start", exception);
                Observe(context, state, "role-adapter", "failed", assembly.RuntimeId, detail: $"{adapter.RoleId}:{diagnostic}");
                throw new InvalidOperationException(diagnostic);
            }
            if (!start.IsReady)
                throw new InvalidOperationException(start.Detail);

            state.Result = new ProvisioningResult(
                state.Manifest.InstanceId,
                state.Manifest.RoleId,
                ServerInstanceState.Ready,
                start.Detail,
                Array.Empty<ManifestValidationError>());
        }
        catch (OperationCanceledException exception)
        {
            try
            {
                await CleanupFailedActivationAsync(state, assembly).ConfigureAwait(false);
                state.Result = Cancelled(state.Manifest, "Role activation was cancelled before readiness was confirmed.");
            }
            catch (Exception cleanupException)
            {
                state.Result = Failed(state.Manifest,
                    $"Role activation was cancelled and cleanup remains pending: {ServerRoleDiagnostic.Describe("activation-cleanup", cleanupException)}");
                throw new InvalidOperationException($"Role activation cancellation cleanup failed: {ServerRoleDiagnostic.Describe("activate", exception)}; {ServerRoleDiagnostic.Describe("cleanup", cleanupException)}");
            }
            throw;
        }
        catch (Exception exception)
        {
            try
            {
                await CleanupFailedActivationAsync(state, assembly).ConfigureAwait(false);
                state.Result = Failed(state.Manifest,
                    $"Role activation failed: {ServerRoleDiagnostic.Describe("activate", exception)}");
            }
            catch (Exception cleanupException)
            {
                state.Result = Failed(state.Manifest,
                    $"Role activation failed and cleanup remains pending: {ServerRoleDiagnostic.Describe("activation-cleanup", cleanupException)}");
                throw new InvalidOperationException($"Role activation and cleanup both failed: {ServerRoleDiagnostic.Describe("activate", exception)}; {ServerRoleDiagnostic.Describe("cleanup", cleanupException)}");
            }
            throw new InvalidOperationException(ServerRoleDiagnostic.Describe("activate", exception));
        }
    }

    private void Observe(WorkflowExecutionContext context, OperationState state, string phase, string status,
        ulong? runtimeId = null, ulong? bundleId = null, string? bundleVersion = null, string? detail = null) =>
        Observe(state.RunId, state, phase, status, runtimeId, bundleId, bundleVersion, detail);

    private void Observe(Guid runId, OperationState state, string phase, string status,
        ulong? runtimeId = null, ulong? bundleId = null, string? bundleVersion = null, string? detail = null)
    {
        if (_observer is null || !_runOperations.ContainsKey(runId))
            return;

        // Sequence allocation and synchronous delivery share one per-operation gate.
        // This makes callback order match the sequence observed by downstream consumers.
        // Observer implementations must remain fast and non-blocking; failures are isolated.
        lock (state.ObservationGate)
        {
            var observation = new ServerRoleExecutionObservation(
                runId, ++state.ObservationSequence, phase, status,
                DateTimeOffset.UtcNow, runtimeId, bundleId, bundleVersion, detail);
            try
            {
                _observer.OnObservation(observation);
            }
            catch
            {
                // Telemetry must never change the provisioning result or suppress cleanup.
                Interlocked.Increment(ref state.ObserverFailureCount);
                Interlocked.Exchange(ref state.LastObserverFailureUtcTicks, DateTimeOffset.UtcNow.UtcDateTime.Ticks);
            }
        }
    }

    private OperationState GetOperation(WorkflowExecutionContext context)
    {
        var operationId = context.GetInput<Guid>(OperationIdInput);
        return _operations.TryGetValue(operationId, out var state)
            ? state
            : throw new InvalidOperationException("The provisioning operation correlation is no longer available.");
    }

    private bool TryGetOperation(Guid runId, out OperationState state)
    {
        if (_runOperations.TryGetValue(runId, out var operationId) &&
            _operations.TryGetValue(operationId, out state!))
            return true;

        state = null!;
        return false;
    }

    private bool HasPendingLifecycle(Guid runId) =>
        TryGetOperation(runId, out var state) &&
        state.Lifecycle is not null &&
        state.Lifecycle.State != ServerRoleLifecycleState.Stopped;

    private async ValueTask CleanupFailedActivationAsync(OperationState state, RuntimeAssembly assembly)
    {
        if (state.Lifecycle is not null)
        {
            await state.Lifecycle.StopAsync(CancellationToken.None).ConfigureAwait(false);
            if (state.Lifecycle.State != ServerRoleLifecycleState.Stopped)
                throw new InvalidOperationException("The role lifecycle adapter did not confirm stop after activation failure.");
        }
        else
        {
            _composer.Forget(assembly.RuntimeId);
        }

        state.Assembly = null;
    }

    private void ReleasePendingInstance(Guid runId)
    {
        if (_runOperations.TryGetValue(runId, out var operationId) &&
            _operations.TryGetValue(operationId, out var state))
            _pendingInstances.TryRemove(state.Manifest.InstanceId, out _);
    }

    private static ProvisioningResult Failed(ServerRoleManifest manifest, string detail) =>
        new(manifest.InstanceId, manifest.RoleId, ServerInstanceState.Failed,
            detail, Array.Empty<ManifestValidationError>());

    private static ProvisioningResult Cancelled(ServerRoleManifest manifest, string detail) =>
        new(manifest.InstanceId, manifest.RoleId, ServerInstanceState.Cancelled,
            detail, Array.Empty<ManifestValidationError>());

    public async ValueTask DisposeAsync()
    {
        await _disposeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            if (!_workflowsDisposed)
            {
                await _workflows.DisposeAsync().ConfigureAwait(false);
                _workflowsDisposed = true;
            }

            foreach (var state in _operations.Values)
            {
                if (state.Lifecycle is null || state.Lifecycle.State == ServerRoleLifecycleState.Stopped)
                    continue;

                await state.Lifecycle.StopAsync(CancellationToken.None).ConfigureAwait(false);
                if (state.Lifecycle.State == ServerRoleLifecycleState.Stopped)
                {
                    state.Assembly = null;
                    ReleasePendingInstance(state.RunId);
                }
            }

            foreach (var notificationAdapter in _adapters.Values.OfType<IServerRoleHostedComponentCompletionNotificationAdapter>())
                notificationAdapter.CompletionObserved -= OnHostedComponentCompletionObserved;

            _disposed = true;
        }
        finally
        {
            _disposeGate.Release();
        }
    }

    private sealed class OperationState(ServerRoleManifest manifest)
    {
        public ServerRoleManifest Manifest { get; } = manifest;
        public Guid RunId { get; set; }
        public ServerRoleCompositionDefinition? Definition { get; set; }
        public RuntimeAssembly? Assembly { get; set; }
        public ServerRoleLifecycleController? Lifecycle { get; set; }
        public ProvisioningResult? Result { get; set; }
        public long ObservationSequence;
        public long ObserverFailureCount;
        public long LastObserverFailureUtcTicks;
        public object ObservationGate { get; } = new();
    }
}
