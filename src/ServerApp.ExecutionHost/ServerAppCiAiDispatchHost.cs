using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

namespace ServerApp.ExecutionHost;

/// <summary>
/// ServerApp orchestration boundary for one persisted CiAi dispatch and its later exact-run
/// reconciliation. The dispatcher is deliberately the authorization-gated wrapper, never the
/// raw GitHub HTTP dispatcher.
/// </summary>
public sealed class ServerAppCiAiDispatchHost
{
    private readonly JsonlCiAiRequestTaskMappingJournal _mappings;
    private readonly AuthorizedGitHubActionsCiAiWorkflowDispatcher _dispatcher;
    private readonly ExecutionCiAiDispatchRunObserver _runObserver;
    private readonly TimeProvider _timeProvider;

    public ServerAppCiAiDispatchHost(
        JsonlCiAiRequestTaskMappingJournal mappings,
        AuthorizedGitHubActionsCiAiWorkflowDispatcher dispatcher,
        ExecutionCiAiDispatchRunObserver runObserver,
        TimeProvider? timeProvider = null)
    {
        _mappings = mappings ?? throw new ArgumentNullException(nameof(mappings));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _runObserver = runObserver ?? throw new ArgumentNullException(nameof(runObserver));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Persists the raWWar dispatch intent before the authorization-gated GitHub POST.
    /// Duplicate intents are returned for reconciliation; they are never blindly resubmitted.
    /// </summary>
    public Task<CiAiDispatchSubmissionResult> SubmitRaWWarAsync(
        ServerAppCiAiDispatchMappingRequest request,
        CancellationToken cancellationToken = default) =>
        SubmitAsync(request, CiWorkflowObserverProfile.RaWWar, cancellationToken);

    /// <summary>
    /// Persists a dispatch intent from a trusted profile before crossing the GitHub boundary.
    /// The supplied dispatcher consumes the one-shot human authorization immediately before POST.
    /// </summary>
    public Task<CiAiDispatchSubmissionResult> SubmitAsync(
        ServerAppCiAiDispatchMappingRequest request,
        CiWorkflowObserverProfile observerProfile,
        CancellationToken cancellationToken = default)
    {
        var mapping = ServerAppCiAiDispatchMappingFactory.Create(request, observerProfile);
        return CiAiDispatchSubmissionCoordinator.SubmitAsync(
            _mappings, mapping, _dispatcher, cancellationToken);
    }

    /// <summary>
    /// Reconciles the persisted intent with independently observed GitHub run metadata and the
    /// exact run/attempt marker artifact. No match or ambiguity remains non-actionable; this
    /// method never dispatches or retries a workflow.
    /// </summary>
    public async Task<CiAiDispatchReconciliationResult> ReconcileAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var snapshot = _mappings.Get(requestId);
        var now = _timeProvider.GetUtcNow();
        if (snapshot.Cancelled || now < snapshot.Mapping.CreatedAt || now > snapshot.Mapping.ExpiresAt)
            return new CiAiDispatchReconciliationResult(CiAiDispatchReconciliationOutcome.NoMatch, null);
        var observations = await _runObserver.ObserveCandidatesAsync(
            snapshot.Mapping, now, cancellationToken).ConfigureAwait(false);
        return CiAiDispatchRunReconciler.Reconcile(
            _mappings, requestId, observations, now);
    }
}
