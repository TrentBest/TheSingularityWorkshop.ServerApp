using ServerApp.Core;
using ServerApp.ExecutionHost;
using TheSingularityWorkshop.FSM_COS;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.MicroBundleDomain;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        if (RepositoryLlmJournalProcessContractChecks.TryRunChild(args, out var childExitCode))
        {
            Environment.ExitCode = childExitCode;
            return;
        }

        RepositoryLlmJournalProcessContractChecks.Run();
        BoundedDiagnosticsExcludeExceptionMessages();
        await SuccessfulRoleActivationIsAExecutionWorkflow();
        await FailedRoleActivationFailsTheExecutionWorkflow();
        await DuplicatePendingInstanceIsRejected();
        await AcceptedWorkflowCanBeCancelled();
        await RunningWorkflowCanBeCancelled();
        await ComposedRoleUsesExecutionAndFsmCos();
        await CompositionFailurePreventsRoleActivation();
        await NotReadyComposedRoleFailsTheWorkflow();
        await DuplicateActiveComposedInstanceIsRejected();
        await ActiveInstanceReservationIsReleasedOnlyAfterConfirmedStop();
        await InProcessHostedComponentRequiresExplicitReadinessAndStopsCleanly();
        await InProcessHostedComponentHealthIsSeparateFromReadinessAndLifecycle();
        await ConcurrentObservationsAreDeliveredInSequence();
        await InProcessHostedComponentCompletionIsObservableWithoutRewritingReadiness();
        await CompletionAfterFailedStopIsObservedOnceAndRemainsRetryable();
        await CompletionDuringTimedOutStopIsObservedAndReservationRemainsHeld();
        await CompletionDuringFailedHostDisposalRemainsObservedAndDisposalIsRetryable();
        await ObserverFailuresAreCountedWithoutChangingWorkflowOutcome();
        await InProcessHostedComponentHealthTimeoutDoesNotBlockDrainOrStop();
        await InProcessHostedComponentWorkAdmissionIsBoundedAndDrainWaitsForInflightWork();
        await InProcessHostedComponentWorkDrainTimeoutIsRetryable();
        await InProcessHostedComponentReadinessTimeoutCleansUp();
        await InProcessHostedComponentDrainAndStopTimeoutsRemainRetryable();
        await InProcessHostedComponentStartFailureCleansUp();
        await InProcessHostedComponentCancellationCleansUp();
        Console.WriteLine("All ServerApp Execution host contract checks passed.");
    }

    private static async Task SuccessfulRoleActivationIsAExecutionWorkflow()
    {
        await using var host = new ExecutionProvisioningHost(new[] { new ReadyRoleAdapter() });
        var submission = host.Submit(CreateManifest("instance-ready"));
        Assert(submission.Status == WorkflowRunStatus.Accepted, "submission should be accepted but not started");

        var result = await host.StartAsync(submission.RunId);
        Assert(result.Status == WorkflowStatus.Succeeded, "ready role should complete its Execution workflow");
        Assert(host.GetSnapshot(submission.RunId).Status == WorkflowRunStatus.Succeeded,
            "Execution should own the terminal workflow status");
        Assert(host.GetProvisioningResult(submission.RunId)?.IsReady == true,
            "ServerApp should report Ready only from the role adapter result");
    }

    private static async Task FailedRoleActivationFailsTheExecutionWorkflow()
    {
        await using var host = new ExecutionProvisioningHost(new[] { new NotReadyRoleAdapter() });
        var submission = host.Submit(CreateManifest("instance-failed"));
        var result = await host.StartAsync(submission.RunId);

        Assert(result.Status == WorkflowStatus.Failed, "a role that does not become Ready must fail its Execution workflow");
        Assert(host.GetProvisioningResult(submission.RunId)?.State == ServerInstanceState.Failed,
            "the structured ServerApp failure result should remain observable");
    }

    private static async Task DuplicatePendingInstanceIsRejected()
    {
        await using var host = new ExecutionProvisioningHost(new[] { new ReadyRoleAdapter() });
        var first = host.Submit(CreateManifest("instance-duplicate"));
        var rejected = false;
        try
        {
            host.Submit(CreateManifest("instance-duplicate"));
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Assert(rejected, "a duplicate pending instance must not create a second Execution run");
        await host.StartAsync(first.RunId);
    }

    private static async Task AcceptedWorkflowCanBeCancelled()
    {
        await using var host = new ExecutionProvisioningHost(new[] { new ReadyRoleAdapter() });
        var submission = host.Submit(CreateManifest("instance-cancelled"));
        Assert(host.Cancel(submission.RunId), "an accepted workflow should be cancellable before start");
        Assert(host.GetSnapshot(submission.RunId).Status == WorkflowRunStatus.Cancelled,
            "Execution should record the accepted run as cancelled");
    }

    private static async Task RunningWorkflowCanBeCancelled()
    {
        var adapter = new BlockingRoleAdapter();
        await using var host = new ExecutionProvisioningHost(new[] { adapter });
        var submission = host.Submit(CreateManifest("instance-running-cancel"));
        var execution = host.StartAsync(submission.RunId);
        await adapter.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert(host.Cancel(submission.RunId), "a running workflow should accept a cooperative cancellation request");
        var result = await execution;
        Assert(result.Status == WorkflowStatus.Cancelled, "Execution should report the running workflow as cancelled");
        Assert(host.GetSnapshot(submission.RunId).Status == WorkflowRunStatus.Cancelled,
            "the retained Execution snapshot should record cancellation");
    }

    private static async Task ComposedRoleUsesExecutionAndFsmCos()
    {
        var loadOrder = new List<ulong>();
        var dependency = new TestBundle(101, "1.0.0", loadOrder);
        var root = new TestBundle(100, "1.0.0", loadOrder, new[] { 101UL });
        var catalog = new TestBundleCatalog(dependency, root);
        var definition = new ServerRoleCompositionDefinition(
            "contract.composed",
            new[] { new MicroBundleManifestEntry(100, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(catalog),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingRuntimeAdapter("contract.composed", isReady: true);
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);

        var submission = host.Submit(CreateManifest("instance-composed", "contract.composed"));
        Assert(submission.Status == WorkflowRunStatus.Accepted, "composed role request should be accepted by Execution");
        var result = await host.StartAsync(submission.RunId);

        Assert(result.Status == WorkflowStatus.Succeeded, "Execution should complete composition and activation steps");
        Assert(host.GetProvisioningResult(submission.RunId)?.IsReady == true,
            "ServerApp should report Ready only after the role runtime adapter confirms it");
        Assert(adapter.ReceivedAssembly is not null, "the role adapter should receive the FSM_COS RuntimeAssembly");
        Assert(adapter.ReceivedAssembly!.TryGetBundle(100, out _), "the requested root bundle should be in RuntimeAssembly");
        Assert(loadOrder.SequenceEqual(new[] { 101UL, 100UL }),
            "FSM_COS should load the dependency before the requested root");
        Assert(host.GetRuntimeAssembly(submission.RunId)?.RuntimeId == adapter.ReceivedAssembly.RuntimeId,
            "the host should retain the composed assembly for the successfully activated role");
        var observations = observer.Observations.ToArray();
        Assert(observations.All(item => item.RunId == submission.RunId),
            "every observation must correlate to the authoritative Execution RunId");
        Assert(observations.Select(item => item.Sequence).SequenceEqual(
            observations.Select(item => item.Sequence).OrderBy(value => value)),
            "observation sequence must be monotonic for one run");
        Assert(observations.Any(item => item.Phase == "bundle" && item.Status == "loaded" &&
            item.BundleId == 100 && item.BundleVersion == "1.0.0"),
            "the host must report the exact loaded bundle identity from RuntimeAssembly");
        Assert(observations.Any(item => item.Phase == "role-adapter" && item.Status == "invocation-started"),
            "the host must report the actual role-adapter invocation boundary");
        Assert(!observations.Any(item => item.Phase == "bundle" && item.Status.StartsWith("invoked", StringComparison.Ordinal)),
            "loaded assembly membership must never be represented as per-bundle invocation");
        Assert(observations.Any(item => item.Phase == "workflow" && item.Status == "succeeded"),
            "the terminal Execution workflow result must be observed");
    }

    private static async Task CompositionFailurePreventsRoleActivation()
    {
        var missingCatalog = new TestBundleCatalog();
        var definition = new ServerRoleCompositionDefinition(
            "contract.missing",
            new[] { new MicroBundleManifestEntry(404, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(missingCatalog),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingRuntimeAdapter("contract.missing", isReady: true);
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });

        var submission = host.Submit(CreateManifest("instance-compose-fail", "contract.missing"));
        var result = await host.StartAsync(submission.RunId);

        Assert(result.Status == WorkflowStatus.Failed, "missing MicroBundle composition should fail the Execution workflow");
        Assert(adapter.StartCount == 0, "role activation must not run when FSM_COS composition fails");
        Assert(host.GetProvisioningResult(submission.RunId)?.State == ServerInstanceState.Failed,
            "composition failure should remain observable as a ServerApp provisioning failure");
    }

    private static async Task NotReadyComposedRoleFailsTheWorkflow()
    {
        var bundle = new TestBundle(200, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.not-ready",
            new[] { new MicroBundleManifestEntry(200, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingRuntimeAdapter("contract.not-ready", isReady: false);
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });

        var submission = host.Submit(CreateManifest("instance-role-not-ready", "contract.not-ready"));
        var result = await host.StartAsync(submission.RunId);

        Assert(result.Status == WorkflowStatus.Failed, "role adapter refusal must fail the Execution workflow");
        Assert(host.GetProvisioningResult(submission.RunId)?.IsReady == false,
            "a composed but unready role must not be reported Ready");
        Assert(host.GetRuntimeAssembly(submission.RunId) is null,
            "a failed activation must not remain advertised as the active runtime assembly");
    }

    private static async Task DuplicateActiveComposedInstanceIsRejected()
    {
        var bundle = new TestBundle(300, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.active-unique",
            new[] { new MicroBundleManifestEntry(300, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingRuntimeAdapter("contract.active-unique", isReady: true);
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-active-duplicate", "contract.active-unique");

        var first = host.Submit(manifest);
        var result = await host.StartAsync(first.RunId);
        Assert(result.Status == WorkflowStatus.Succeeded,
            "the first composed role should become active before duplicate admission is checked");
        Assert(host.GetProvisioningResult(first.RunId)?.IsReady == true,
            "the first instance should remain Ready");

        var rejected = false;
        try
        {
            host.Submit(manifest);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Assert(rejected,
            "an active composed role must retain its InstanceId reservation until its host lifecycle confirms stop");
    }


    private static async Task ActiveInstanceReservationIsReleasedOnlyAfterConfirmedStop()
    {
        var bundle = new TestBundle(301, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.lifecycle",
            new[] { new MicroBundleManifestEntry(301, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingLifecycleAdapter("contract.lifecycle") { StopFailuresRemaining = 1 };
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-lifecycle", "contract.lifecycle");

        var first = host.Submit(manifest);
        var started = await host.StartAsync(first.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "lifecycle role should become active");
        Assert(host.GetLifecycleController(first.RunId)?.State == ServerRoleLifecycleState.Running,
            "a ready lifecycle-capable role should begin in Running state");

        await host.DrainRoleAsync(first.RunId);
        Assert(host.GetLifecycleController(first.RunId)?.State == ServerRoleLifecycleState.Drained,
            "explicit drain should transition the role to Drained");

        var firstStopFailed = false;
        try
        {
            await host.StopRoleAsync(first.RunId);
        }
        catch (InvalidOperationException)
        {
            firstStopFailed = true;
        }
        Assert(firstStopFailed, "a negative stop acknowledgement must be surfaced as a failed stop");
        Assert(host.GetLifecycleController(first.RunId)?.State == ServerRoleLifecycleState.Drained,
            "a failed stop must remain retryable from Drained");
        Assert(host.GetRuntimeAssembly(first.RunId) is not null,
            "the runtime assembly must remain retained while role termination is unconfirmed");

        var duplicateRejected = false;
        try
        {
            host.Submit(manifest);
        }
        catch (InvalidOperationException)
        {
            duplicateRejected = true;
        }
        Assert(duplicateRejected, "the instance reservation must remain held until stop is confirmed");

        await host.StopRoleAsync(first.RunId);
        Assert(host.GetLifecycleController(first.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "a confirmed stop should transition the role to Stopped");
        Assert(host.GetRuntimeAssembly(first.RunId) is null,
            "the host should release its RuntimeAssembly reference after confirmed stop");
        Assert(adapter.DrainCount == 1, "a previously drained role must not be drained again during stop retry");
        Assert(adapter.StopCount == 2, "the failed stop should be retried exactly once");

        var replacement = host.Submit(manifest);
        Assert(replacement.Status == WorkflowRunStatus.Accepted,
            "the same InstanceId may be provisioned again after confirmed stop");
        Assert(host.Cancel(replacement.RunId),
            "the replacement acceptance can be cancelled to release its pending reservation");
    }


    private static async Task InProcessHostedComponentCompletionIsObservableWithoutRewritingReadiness()
    {
        var bundle = new TestBundle(407, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-completion",
            new[] { new MicroBundleManifestEntry(407, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingCompletionHostedComponent();
        var factory = new RecordingCompletionHostedComponentFactory("contract.hosted-completion", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(1));
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var submission = host.Submit(CreateManifest("instance-hosted-completion", "contract.hosted-completion"));

        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded,
            "the role should become ready before its optional lifetime task is observed");
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status == ServerRoleHostedComponentCompletionStatus.Running,
            "a pending component lifetime task should be observable as Running");

        var injected = new InvalidOperationException("Secret component failure detail must not escape.");
        component.FailCompletion(injected);
        await observer.CompletionObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var failed = host.GetRoleCompletionSnapshot(submission.RunId);
        Assert(failed?.Status == ServerRoleHostedComponentCompletionStatus.FaultedUnexpectedly,
            "a faulted lifetime task before confirmed stop should be observable as an unexpected component exit");
        Assert(observer.Observations.Any(item =>
                item.Phase == "role-completion" && item.Status == "faultedunexpectedly"),
            "the host should proactively notify its observer when the captured completion task faults");
        Assert(host.GetObserverDeliveryHealthSnapshot(submission.RunId).FailureCount == 0,
            "successful completion notification delivery should leave observer health clear");
        Assert(failed!.ExceptionType == nameof(InvalidOperationException) && failed.HResult == injected.HResult,
            "the completion snapshot should retain safe exception type and HRESULT metadata");
        Assert(!failed!.ToString().Contains("Secret component failure detail", StringComparison.Ordinal),
            "the completion snapshot must not retain arbitrary exception messages");
        Assert(component.CompletionReadCount == 1,
            "the host should capture the component's completion task once and reuse that stable task for every snapshot");
        Assert(host.GetSnapshot(submission.RunId).Status == WorkflowRunStatus.Succeeded &&
            host.GetProvisioningResult(submission.RunId)?.IsReady == true,
            "an unexpected completion observation must not rewrite the authoritative workflow result or readiness");

        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status == ServerRoleHostedComponentCompletionStatus.Stopped,
            "confirmed host stop should supersede the active completion snapshot with Stopped");
    }

    private static async Task CompletionAfterFailedStopIsObservedOnceAndRemainsRetryable()
    {
        var bundle = new TestBundle(411, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.failed-stop-completion",
            new[] { new MicroBundleManifestEntry(411, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingCompletionHostedComponent { StopFailuresRemaining = 1 };
        var factory = new RecordingCompletionHostedComponentFactory("contract.failed-stop-completion", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var manifest = CreateManifest("instance-failed-stop-completion", "contract.failed-stop-completion");
        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the component should become ready before stop is attempted");

        var stopFailed = false;
        try
        {
            await host.StopRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            stopFailed = true;
        }
        Assert(stopFailed, "the injected negative stop acknowledgement must be surfaced");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Drained,
            "a failed stop must remain retryable from Drained");
        Assert(host.GetRuntimeAssembly(submission.RunId) is not null,
            "the runtime assembly must remain retained until stop is confirmed");

        component.CompleteNormally();
        await observer.CompletionObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var completion = host.GetRoleCompletionSnapshot(submission.RunId);
        Assert(completion?.Status == ServerRoleHostedComponentCompletionStatus.ExitedUnexpectedly,
            "natural completion before confirmed stop must remain an unexpected exit");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "completion after a failed stop must produce exactly one proactive observation");

        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "a subsequent confirmed stop must complete the retryable lifecycle");
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status == ServerRoleHostedComponentCompletionStatus.Stopped,
            "confirmed stop must supersede the unexpected completion snapshot");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "stop retry must not publish a duplicate completion observation");
        Assert(component.StopCount == 2,
            "the failed stop should be retried exactly once");
    }

    private static async Task CompletionDuringTimedOutStopIsObservedAndReservationRemainsHeld()
    {
        var bundle = new TestBundle(412, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.stop-timeout-completion",
            new[] { new MicroBundleManifestEntry(412, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingCompletionHostedComponent { BlockStop = true };
        var factory = new RecordingCompletionHostedComponentFactory("contract.stop-timeout-completion", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(20));
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var manifest = CreateManifest("instance-stop-timeout-completion", "contract.stop-timeout-completion");
        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the component should become ready before timed stop");

        var stopTimedOut = false;
        try
        {
            await host.StopRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            stopTimedOut = true;
        }
        Assert(stopTimedOut, "a stop deadline must fail explicitly when the component does not stop");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Drained,
            "a timed-out stop must remain retryable from Drained");
        Assert(host.GetRuntimeAssembly(submission.RunId) is not null,
            "a timed-out stop must retain the runtime assembly and instance reservation");

        var duplicateRejected = false;
        try
        {
            host.Submit(manifest);
        }
        catch (InvalidOperationException)
        {
            duplicateRejected = true;
        }
        Assert(duplicateRejected, "a timed-out stop must not release the instance reservation");

        component.CompleteNormally();
        await observer.CompletionObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status ==
            ServerRoleHostedComponentCompletionStatus.ExitedUnexpectedly,
            "completion before confirmed stop must be reported as unexpected after stop timeout");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "completion during timed-out stop must produce exactly one proactive observation");

        component.BlockStop = false;
        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "a later confirmed stop must finish the lifecycle");
        Assert(host.GetRuntimeAssembly(submission.RunId) is null,
            "the runtime assembly must be released only after confirmed stop");
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status ==
            ServerRoleHostedComponentCompletionStatus.Stopped,
            "confirmed stop must replace the earlier unexpected completion snapshot");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "successful retry must not duplicate the completion observation");
        Assert(component.StopCount == 2, "the timed-out stop must be retried exactly once");

        var replacement = host.Submit(manifest);
        Assert(replacement.Status == WorkflowRunStatus.Accepted,
            "the instance reservation should be released after stop confirmation");
        Assert(host.Cancel(replacement.RunId), "the replacement acceptance should be cancellable");
    }

    private static async Task CompletionDuringFailedHostDisposalRemainsObservedAndDisposalIsRetryable()
    {
        var bundle = new TestBundle(413, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.dispose-completion",
            new[] { new MicroBundleManifestEntry(413, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingCompletionHostedComponent { StopFailuresRemaining = 1 };
        var factory = new RecordingCompletionHostedComponentFactory("contract.dispose-completion", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        var observer = new RecordingExecutionObserver();
        var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var manifest = CreateManifest("instance-dispose-completion", "contract.dispose-completion");
        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the component should become ready before host disposal");

        var disposalFailed = false;
        try
        {
            await host.DisposeAsync();
        }
        catch (InvalidOperationException)
        {
            disposalFailed = true;
        }
        Assert(disposalFailed, "the injected stop failure must be surfaced by host disposal");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Drained,
            "failed host disposal must leave the role drained and retryable");
        Assert(host.GetRuntimeAssembly(submission.RunId) is not null,
            "failed host disposal must retain the runtime assembly until stop is confirmed");

        component.CompleteNormally();
        await observer.CompletionObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status ==
            ServerRoleHostedComponentCompletionStatus.ExitedUnexpectedly,
            "natural completion after failed host disposal must remain observable");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "completion after failed host disposal must produce exactly one observation");

        await host.DisposeAsync();
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "a second host disposal must retry and confirm stop");
        Assert(host.GetRuntimeAssembly(submission.RunId) is null,
            "successful disposal retry must release the runtime assembly");
        Assert(host.GetRoleCompletionSnapshot(submission.RunId)?.Status ==
            ServerRoleHostedComponentCompletionStatus.Stopped,
            "confirmed stop during disposal retry must supersede the unexpected completion snapshot");
        Assert(observer.Observations.Count(item => item.Phase == "role-completion") == 1,
            "successful disposal retry must not duplicate the completion observation");
        Assert(component.StopCount == 2,
            "host disposal must retry only the failed stop operation");
    }

    private static async Task ObserverFailuresAreCountedWithoutChangingWorkflowOutcome()
    {
        var bundle = new TestBundle(409, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.observer-failure",
            new[] { new MicroBundleManifestEntry(409, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var adapter = new RecordingRuntimeAdapter("contract.observer-failure", isReady: true);
        await using var host = new ExecutionComposedProvisioningHost(
            composer, new[] { adapter }, new ThrowingExecutionObserver());

        var submission = host.Submit(CreateManifest("instance-observer-failure", "contract.observer-failure"));
        var result = await host.StartAsync(submission.RunId);
        var observerHealth = host.GetObserverDeliveryHealthSnapshot(submission.RunId);

        Assert(result.Status == WorkflowStatus.Succeeded &&
            host.GetProvisioningResult(submission.RunId)?.IsReady == true,
            "observer failures must not rewrite the authoritative workflow outcome or readiness");
        Assert(observerHealth.FailureCount > 0 && observerHealth.LastFailureAt is not null,
            "observer delivery failures should be visible through bounded failure count and timestamp metadata");
    }

    private static async Task InProcessHostedComponentRequiresExplicitReadinessAndStopsCleanly()
    {
        var bundle = new TestBundle(401, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted",
            new[] { new MicroBundleManifestEntry(401, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHostedComponent(signalReady: true);
        var factory = new RecordingHostedComponentFactory("contract.hosted", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(1));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-hosted", "contract.hosted");

        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded,
            "the in-process component should become Ready only after its explicit readiness task completes");
        Assert(component.StartCount == 1 && component.ReadinessWaitCount == 1,
            "the adapter must start the component and await its readiness signal");

        var assembly = host.GetRuntimeAssembly(submission.RunId)
            ?? throw new InvalidOperationException("The ready role must retain its runtime assembly.");
        var wrongRoleRejected = false;
        try
        {
            await adapter.DrainAsync(
                CreateManifest("instance-hosted", "contract.other"),
                assembly,
                CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            wrongRoleRejected = true;
        }
        Assert(wrongRoleRejected,
            "the hosted adapter must reject a lifecycle request whose manifest RoleId does not match its host-registered factory");

        await host.DrainRoleAsync(submission.RunId);
        await host.StopRoleAsync(submission.RunId);
        Assert(component.DrainCount == 1 && component.StopCount == 1 && component.DisposeCount == 1,
            "drain, stop, and disposal should each occur exactly once");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "the host lifecycle should finish only after the component stops");
    }

    private static async Task ConcurrentObservationsAreDeliveredInSequence()
    {
        var bundle = new TestBundle(407, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.observation-order",
            new[] { new MicroBundleManifestEntry(407, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHealthyHostedComponent();
        var factory = new RecordingHealthyHostedComponentFactory("contract.observation-order", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(1));
        var observer = new BlockingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var submission = host.Submit(CreateManifest("instance-observation-order", "contract.observation-order"));
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the observation-order fixture must become ready");

        var first = Task.Run(async () => await host.GetRoleHealthAsync(submission.RunId));
        await observer.FirstHealthObservationEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = Task.Run(async () => await host.GetRoleHealthAsync(submission.RunId));
        await component.SecondHealthQueryEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(!observer.SecondHealthObservationEntered.Task.IsCompleted,
            "a concurrent observer callback must wait until the earlier sequence has been delivered");

        observer.ReleaseFirstHealthObservation.TrySetResult();
        await Task.WhenAll(first, second);
        var health = observer.Observations.Where(item => item.Phase == "role-health").ToArray();
        Assert(health.Length == 2 &&
            health.Select(item => item.Sequence).SequenceEqual(health.Select(item => item.Sequence).OrderBy(value => value)),
            "per-run observation delivery order must match monotonically increasing sequence values");
    }

    private static async Task InProcessHostedComponentHealthIsSeparateFromReadinessAndLifecycle()
    {
        var bundle = new TestBundle(406, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-health",
            new[] { new MicroBundleManifestEntry(406, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHealthyHostedComponent();
        var factory = new RecordingHealthyHostedComponentFactory("contract.hosted-health", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(1));
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var manifest = CreateManifest("instance-hosted-health", "contract.hosted-health");

        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded,
            "the component must first satisfy the independent readiness contract");
        var healthy = await host.GetRoleHealthAsync(submission.RunId);
        Assert(healthy.Status == ServerRoleHostedComponentHealthStatus.Healthy,
            "the health provider should report its current healthy observation");

        component.Health = new ServerRoleHostedComponentHealth(
            ServerRoleHostedComponentHealthStatus.Unhealthy,
            "Injected subsystem failure.");
        var unhealthy = await host.GetRoleHealthAsync(submission.RunId);
        Assert(unhealthy.Status == ServerRoleHostedComponentHealthStatus.Unhealthy,
            "the adapter must expose a later unhealthy observation");
        Assert(host.GetProvisioningResult(submission.RunId)?.IsReady == true,
            "a health observation must not rewrite the successful readiness or workflow result");
        Assert(host.GetSnapshot(submission.RunId).Status == WorkflowRunStatus.Succeeded,
            "component health must remain distinct from the completed Execution workflow outcome");
        Assert(component.HealthObservationCount == 2,
            "each health query should invoke the host-registered component provider exactly once");
        var healthObservations = observer.Observations
            .Where(item => item.Phase == "role-health")
            .ToArray();
        Assert(healthObservations.Length == 2 &&
            healthObservations.Any(item => item.Status == "healthy") &&
            healthObservations.Any(item => item.Status == "unhealthy"),
            "the host should emit correlated observations for the current role-health result");

        await host.DrainRoleAsync(submission.RunId);
        await host.StopRoleAsync(submission.RunId);
        var stopped = await host.GetRoleHealthAsync(submission.RunId);
        Assert(stopped.Status == ServerRoleHostedComponentHealthStatus.Unhealthy,
            "a stopped component must not continue to report healthy");
    }

    private static async Task InProcessHostedComponentHealthTimeoutDoesNotBlockDrainOrStop()
    {
        var bundle = new TestBundle(407, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-health-timeout",
            new[] { new MicroBundleManifestEntry(407, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHealthyHostedComponent { BlockHealth = true };
        var factory = new RecordingHealthyHostedComponentFactory("contract.hosted-health-timeout", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory,
            TimeSpan.FromSeconds(1),
            healthTimeout: TimeSpan.FromMilliseconds(20));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var submission = host.Submit(CreateManifest("instance-hosted-health-timeout", "contract.hosted-health-timeout"));
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the health-timeout component should first become Ready");

        var health = await host.GetRoleHealthAsync(submission.RunId);
        Assert(health.Status == ServerRoleHostedComponentHealthStatus.Unhealthy &&
            health.Detail.Contains("timed out", StringComparison.OrdinalIgnoreCase),
            "a health provider that exceeds its deadline must report an unhealthy timeout observation");
        await host.DrainRoleAsync(submission.RunId);
        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "a timed-out cooperative health observation must release the lifecycle gate for drain and stop");
    }

    private static async Task InProcessHostedComponentWorkAdmissionIsBoundedAndDrainWaitsForInflightWork()
    {
        var bundle = new TestBundle(408, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-work",
            new[] { new MicroBundleManifestEntry(408, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingWorkHostedComponent();
        var factory = new RecordingWorkHostedComponentFactory("contract.hosted-work", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory,
            TimeSpan.FromSeconds(1),
            drainTimeout: TimeSpan.FromSeconds(1),
            stopTimeout: TimeSpan.FromSeconds(1));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var submission = host.Submit(CreateManifest("instance-hosted-work", "contract.hosted-work"));
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the bounded-work component should become Ready");

        Assert(component.TryBeginWork(out var lease), "the first operation should acquire the sole work slot");
        Assert(!component.TryBeginWork(out _), "the component must reject work when its in-flight limit is full");
        var admittedSnapshot = host.GetRoleWorkSnapshot(submission.RunId);
        Assert(admittedSnapshot is { AdmissionOpen: true, InFlight: 1, Accepted: 1, Rejected: 1 },
            "the host should expose the active role's bounded-work counters without mutating admission");
        var draining = host.DrainRoleAsync(submission.RunId).AsTask();
        await component.AdmissionCloseRequested.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert(!component.TryBeginWork(out _), "drain must close admission before waiting for active work");
        Assert(!draining.IsCompleted, "drain must wait while an admitted operation still owns its lease");

        lease!.Dispose();
        await draining.WaitAsync(TimeSpan.FromSeconds(1));
        var snapshot = component.WorkSnapshot;
        Assert(!snapshot.AdmissionOpen && snapshot.InFlight == 0,
            "successful drain must leave admission closed with no in-flight work");
        Assert(snapshot.Accepted == 1 && snapshot.Rejected == 2,
            "the admission snapshot must account for accepted, capacity-rejected, and drain-rejected work");
        var drainedSnapshot = host.GetRoleWorkSnapshot(submission.RunId);
        Assert(drainedSnapshot is { AdmissionOpen: false, InFlight: 0, Accepted: 1, Rejected: 2 },
            "the host should expose the closed, idle admission state after a successful drain");

        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetRoleWorkSnapshot(submission.RunId) is null,
            "a stopped role must no longer expose an active work-admission snapshot");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "the host should stop the component after admitted work drains");
    }

    private static async Task InProcessHostedComponentWorkDrainTimeoutIsRetryable()
    {
        var bundle = new TestBundle(409, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-work-timeout",
            new[] { new MicroBundleManifestEntry(409, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingWorkHostedComponent();
        var factory = new RecordingWorkHostedComponentFactory("contract.hosted-work-timeout", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory,
            TimeSpan.FromSeconds(1),
            drainTimeout: TimeSpan.FromMilliseconds(20),
            stopTimeout: TimeSpan.FromSeconds(1));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var submission = host.Submit(CreateManifest("instance-hosted-work-timeout", "contract.hosted-work-timeout"));
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the work-timeout component should become Ready");
        Assert(component.TryBeginWork(out var lease), "the operation should acquire its work lease");

        var timedOut = false;
        try
        {
            await host.DrainRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            timedOut = true;
        }
        Assert(timedOut, "drain must report timeout while admitted work remains in flight");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Running,
            "a timed-out work drain must leave the role Running and retryable");
        Assert(!component.TryBeginWork(out _),
            "a timed-out drain must keep admission closed rather than accepting new work");

        lease!.Dispose();
        await host.DrainRoleAsync(submission.RunId);
        Assert(component.WorkSnapshot.InFlight == 0,
            "a retried drain must complete after the outstanding work lease is released");
        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "the role should stop after the retried work drain succeeds");
    }

    private static async Task InProcessHostedComponentReadinessTimeoutCleansUp()
    {
        var bundle = new TestBundle(402, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-timeout",
            new[] { new MicroBundleManifestEntry(402, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHostedComponent(signalReady: false);
        var factory = new RecordingHostedComponentFactory("contract.hosted-timeout", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromMilliseconds(20));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-hosted-timeout", "contract.hosted-timeout");

        var submission = host.Submit(manifest);
        var result = await host.StartAsync(submission.RunId);
        Assert(result.Status == WorkflowStatus.Failed,
            "a component that does not signal readiness before the configured deadline must fail activation");
        Assert(component.StopCount == 1 && component.DisposeCount == 1,
            "readiness timeout must stop and dispose the partially started component");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "successful timeout cleanup should leave no active lifecycle");
        var replacement = host.Submit(manifest);
        Assert(replacement.Status == WorkflowRunStatus.Accepted,
            "the InstanceId reservation should be released after timeout cleanup is confirmed");
        Assert(host.Cancel(replacement.RunId), "the replacement acceptance should be cancellable");
    }


    private static async Task InProcessHostedComponentDrainAndStopTimeoutsRemainRetryable()
    {
        var bundle = new TestBundle(403, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-timeouts",
            new[] { new MicroBundleManifestEntry(403, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHostedComponent(signalReady: true) { BlockDrain = true };
        var factory = new RecordingHostedComponentFactory("contract.hosted-timeouts", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(
            factory,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(20));
        var observer = new RecordingExecutionObserver();
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter }, observer);
        var manifest = CreateManifest("instance-hosted-timeouts", "contract.hosted-timeouts");

        var submission = host.Submit(manifest);
        var started = await host.StartAsync(submission.RunId);
        Assert(started.Status == WorkflowStatus.Succeeded, "the timeout fixture should first become Ready");

        var drainTimedOut = false;
        try
        {
            await host.DrainRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            drainTimedOut = true;
        }
        Assert(drainTimedOut, "a drain exceeding its configured deadline must fail explicitly");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Running,
            "a timed-out drain must return to Running so it can be retried");
        Assert(host.GetRuntimeAssembly(submission.RunId) is not null,
            "a timed-out drain must retain the runtime and reservation");

        component.BlockDrain = false;
        await host.DrainRoleAsync(submission.RunId);
        component.BlockStop = true;
        var stopTimedOut = false;
        try
        {
            await host.StopRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            stopTimedOut = true;
        }
        Assert(stopTimedOut, "a stop exceeding its configured deadline must fail explicitly");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Drained,
            "a timed-out stop must remain retryable from Drained");

        var duplicateRejected = false;
        try
        {
            host.Submit(manifest);
        }
        catch (InvalidOperationException)
        {
            duplicateRejected = true;
        }
        Assert(duplicateRejected, "the instance reservation must remain held after a stop timeout");

        component.BlockStop = false;
        component.DisposeFailuresRemaining = 1;
        var disposeFailed = false;
        try
        {
            await host.StopRoleAsync(submission.RunId);
        }
        catch (InvalidOperationException)
        {
            disposeFailed = true;
        }
        Assert(disposeFailed, "a component disposal failure must be surfaced without releasing the lifecycle reservation");
        Assert(observer.Observations.Any(item => item.Phase == "role-lifecycle" && item.Status == "stop-failed" &&
            item.Detail?.Contains("dispose-failed", StringComparison.Ordinal) == true),
            "the host must emit a bounded, correlated failure observation when component disposal fails");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Drained,
            "a disposal failure after component stop must remain retryable");
        Assert(component.StopCount == 2 && component.DisposeCount == 1,
            "a disposal failure must not invoke component stop a second time");

        await host.StopRoleAsync(submission.RunId);
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "the timed-out stop should complete on retry");
        Assert(component.StopCount == 2 && component.DisposeCount == 2,
            "the stop retry should retry disposal without repeating the already-confirmed component stop");
    }


    private static async Task InProcessHostedComponentStartFailureCleansUp()
    {
        var bundle = new TestBundle(404, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-start-failure",
            new[] { new MicroBundleManifestEntry(404, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHostedComponent(signalReady: true) { FailStart = true };
        var factory = new RecordingHostedComponentFactory("contract.hosted-start-failure", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(1));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-hosted-start-failure", "contract.hosted-start-failure");

        var submission = host.Submit(manifest);
        var result = await host.StartAsync(submission.RunId);
        Assert(result.Status == WorkflowStatus.Failed, "a component start exception must fail provisioning");
        Assert(component.StopCount == 1 && component.DisposeCount == 1,
            "a component start exception must trigger stop and disposal cleanup");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "successful startup-failure cleanup must close the lifecycle");
    }

    private static async Task InProcessHostedComponentCancellationCleansUp()
    {
        var bundle = new TestBundle(405, "1.0.0", new List<ulong>());
        var definition = new ServerRoleCompositionDefinition(
            "contract.hosted-cancel",
            new[] { new MicroBundleManifestEntry(405, "1.0.0") });
        var composer = new ServerRoleRuntimeComposer(
            new FsmCos(new TestBundleCatalog(bundle)),
            new TestRoleCompositionCatalog(definition));
        var component = new RecordingHostedComponent(signalReady: false);
        var factory = new RecordingHostedComponentFactory("contract.hosted-cancel", component);
        var adapter = new InProcessServerRoleRuntimeAdapter(factory, TimeSpan.FromSeconds(5));
        await using var host = new ExecutionComposedProvisioningHost(composer, new[] { adapter });
        var manifest = CreateManifest("instance-hosted-cancel", "contract.hosted-cancel");

        var submission = host.Submit(manifest);
        var startTask = host.StartAsync(submission.RunId);
        await component.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert(host.Cancel(submission.RunId), "Execution should accept cancellation while readiness is pending");
        var result = await startTask;
        Assert(result.Status == WorkflowStatus.Cancelled,
            "cancellation during readiness must remain a cancelled workflow outcome");
        Assert(component.StopCount == 1 && component.DisposeCount == 1,
            "cancellation during readiness must stop and dispose the component");
        Assert(host.GetLifecycleController(submission.RunId)?.State == ServerRoleLifecycleState.Stopped,
            "cancellation cleanup must confirm the hosted component lifecycle is stopped");
        var replacement = host.Submit(manifest);
        Assert(replacement.Status == WorkflowRunStatus.Accepted,
            "the instance reservation should be released after cancellation cleanup is confirmed");
        Assert(host.Cancel(replacement.RunId), "the replacement acceptance should be cancellable");
    }

    private static void BoundedDiagnosticsExcludeExceptionMessages()
    {
        const string secret = "private-token-value-that-must-never-appear-in-diagnostics";
        var exception = new InvalidOperationException(secret + new string('x', 512));
        var diagnostic = ServerRoleDiagnostic.Describe("component-health", exception);

        Assert(diagnostic.Contains("component-health", StringComparison.Ordinal),
            "the diagnostic should retain its bounded stage identifier");
        Assert(diagnostic.Contains(nameof(InvalidOperationException), StringComparison.Ordinal),
            "the diagnostic should retain the exception type");
        Assert(!diagnostic.Contains(secret, StringComparison.Ordinal),
            "the diagnostic must never include arbitrary exception messages");
        Assert(diagnostic.Contains("HRESULT 0x", StringComparison.Ordinal),
            "the diagnostic should retain the exception HRESULT alongside its bounded type and stage");
        Assert(diagnostic.Length <= ServerRoleDiagnostic.MaximumDescriptionLength,
            "the diagnostic must remain within its documented maximum length");
    }

    private static ServerRoleManifest CreateManifest(string instanceId) => new()
    {
        SchemaVersion = 1,
        InstanceId = instanceId,
        RoleId = "contract.ready",
        Dependencies = Array.Empty<string>(),
        Resources = new ResourceRequirements { CpuCores = 1, MemoryMiB = 64 }
    };

    private static ServerRoleManifest CreateManifest(string instanceId, string roleId) => new()
    {
        SchemaVersion = 1,
        InstanceId = instanceId,
        RoleId = roleId,
        Dependencies = Array.Empty<string>(),
        Resources = new ResourceRequirements { CpuCores = 1, MemoryMiB = 64 }
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class BlockingExecutionObserver : IServerRoleExecutionObserver
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<ServerRoleExecutionObservation> _observations = new();
        private int _healthObservationCount;

        public IReadOnlyCollection<ServerRoleExecutionObservation> Observations => _observations.ToArray();
        public TaskCompletionSource FirstHealthObservationEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondHealthObservationEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstHealthObservation { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnObservation(ServerRoleExecutionObservation observation)
        {
            _observations.Enqueue(observation);
            if (observation.Phase != "role-health")
                return;

            if (Interlocked.Increment(ref _healthObservationCount) == 1)
            {
                FirstHealthObservationEntered.TrySetResult();
                ReleaseFirstHealthObservation.Task.GetAwaiter().GetResult();
            }
            else
            {
                SecondHealthObservationEntered.TrySetResult();
            }
        }
    }

    private sealed class ThrowingExecutionObserver : IServerRoleExecutionObserver
    {
        public void OnObservation(ServerRoleExecutionObservation observation) =>
            throw new InvalidOperationException("Observer fixture detail must not escape.");
    }

    private sealed class RecordingExecutionObserver : IServerRoleExecutionObserver
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<ServerRoleExecutionObservation> _observations = new();
        public IReadOnlyCollection<ServerRoleExecutionObservation> Observations => _observations.ToArray();
        public TaskCompletionSource CompletionObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnObservation(ServerRoleExecutionObservation observation)
        {
            _observations.Enqueue(observation);
            if (observation.Phase == "role-completion")
                CompletionObserved.TrySetResult();
        }
    }

    private sealed class ReadyRoleAdapter : IServerRoleAdapter
    {
        public string RoleId => "contract.ready";

        public ValueTask<RoleStartResult> StartAsync(
            ServerRoleManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new RoleStartResult(true, "Contract fixture reports ready."));
        }
    }

    private sealed class BlockingRoleAdapter : IServerRoleAdapter
    {
        public string RoleId => "contract.ready";
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<RoleStartResult> StartAsync(
            ServerRoleManifest manifest, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new RoleStartResult(true, "The blocking fixture should not complete normally.");
        }
    }

    private sealed class NotReadyRoleAdapter : IServerRoleAdapter
    {
        public string RoleId => "contract.ready";

        public ValueTask<RoleStartResult> StartAsync(
            ServerRoleManifest manifest, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new RoleStartResult(false, "Contract fixture refused readiness."));
    }

    private sealed class TestRoleCompositionCatalog(params ServerRoleCompositionDefinition[] definitions)
        : IServerRoleCompositionCatalog
    {
        private readonly IReadOnlyDictionary<string, ServerRoleCompositionDefinition> _definitions =
            definitions.ToDictionary(definition => definition.RoleId, StringComparer.Ordinal);

        public bool TryGetDefinition(string roleId, out ServerRoleCompositionDefinition? definition) =>
            _definitions.TryGetValue(roleId, out definition);
    }

    private sealed class TestBundleCatalog(params IMicroBundle[] bundles) : IMicroBundleCatalog
    {
        private readonly IReadOnlyDictionary<ulong, IMicroBundle> _bundles =
            bundles.ToDictionary(bundle => bundle.Id);

        public bool TryResolve(ulong bundleId, string version, out IMicroBundle? bundle)
        {
            if (_bundles.TryGetValue(bundleId, out var found) &&
                string.Equals(found.Descriptor.Version, version, StringComparison.Ordinal))
            {
                bundle = found;
                return true;
            }

            bundle = null;
            return false;
        }

        public bool TryResolve(ulong bundleId, out IMicroBundle? bundle) =>
            _bundles.TryGetValue(bundleId, out bundle);
    }

    private sealed class TestBundle : IMicroBundle
    {
        private readonly IList<ulong> _loadOrder;

        public TestBundle(
            ulong id,
            string version,
            IList<ulong> loadOrder,
            IEnumerable<ulong>? dependencyIds = null)
        {
            _loadOrder = loadOrder;
            var ids = (dependencyIds ?? Array.Empty<ulong>()).ToArray();
            Descriptor = new MicroBundleDescriptor(
                id,
                version,
                dependencies: ids.Select(dependencyId => new MicroBundleDependency(dependencyId)));
            Dependencies = ids
                .Select(dependencyId => new MicroBundleDependencyRequest(dependencyId, ReadOnlyMemory<byte>.Empty))
                .ToArray();
        }

        public MicroBundleDescriptor Descriptor { get; }
        public ulong Id => Descriptor.Id;
        public IReadOnlyList<MicroBundleDependencyRequest> Dependencies { get; }

        public void Load(IMicroBundleLoadContext context) => _loadOrder.Add(Id);
        public bool Arbitrate(IMicroBundleArbitrationContext context, int roundIndex) => false;
    }

    private sealed class RecordingCompletionHostedComponentFactory(
        string roleId,
        RecordingCompletionHostedComponent component) : IServerRoleHostedComponentFactory
    {
        public string RoleId { get; } = roleId;
        public IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context) => component;
    }

    private sealed class RecordingHostedComponentFactory(
        string roleId,
        RecordingHostedComponent component) : IServerRoleHostedComponentFactory
    {
        public string RoleId { get; } = roleId;
        public IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context) => component;
    }

    private sealed class RecordingHealthyHostedComponentFactory(
        string roleId,
        RecordingHealthyHostedComponent component) : IServerRoleHostedComponentFactory
    {
        public string RoleId { get; } = roleId;
        public IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context) => component;
    }

    private sealed class RecordingWorkHostedComponentFactory(
        string roleId,
        RecordingWorkHostedComponent component) : IServerRoleHostedComponentFactory
    {
        public string RoleId { get; } = roleId;
        public IServerRoleHostedComponent Create(ServerRoleHostedComponentContext context) => component;
    }

    private sealed class RecordingWorkHostedComponent :
        IServerRoleHostedComponent,
        IServerRoleHostedWorkComponent
    {
        private readonly TaskCompletionSource _ready =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ServerRoleHostedWorkAdmission _admission = new(1);

        public TaskCompletionSource AdmissionCloseRequested { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ServerRoleHostedWorkSnapshot WorkSnapshot => _admission.GetSnapshot();

        public ServerRoleHostedWorkSnapshot GetWorkSnapshot() => _admission.GetSnapshot();

        public bool TryBeginWork(out ServerRoleHostedWorkAdmission.WorkLease? lease) =>
            _admission.TryAcquire(out lease);

        public ValueTask StartAsync(ServerRoleHostedComponentContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ready.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public async ValueTask WaitForReadyAsync(CancellationToken cancellationToken) =>
            await _ready.Task.WaitAsync(cancellationToken);

        public async ValueTask CloseAdmissionAndDrainAsync(CancellationToken cancellationToken)
        {
            AdmissionCloseRequested.TrySetResult();
            await _admission.CloseAdmissionAndDrainAsync(cancellationToken);
        }

        public ValueTask DrainAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingHealthyHostedComponent :
        IServerRoleHostedComponent,
        IServerRoleHostedComponentHealthProvider
    {
        private readonly TaskCompletionSource _ready =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ServerRoleHostedComponentHealth Health { get; set; } =
            new(ServerRoleHostedComponentHealthStatus.Healthy, "All fixture checks are healthy.");
        private int _healthObservationCount;
        public int HealthObservationCount => Volatile.Read(ref _healthObservationCount);
        public TaskCompletionSource SecondHealthQueryEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool BlockHealth { get; set; }

        public ValueTask StartAsync(ServerRoleHostedComponentContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ready.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public async ValueTask WaitForReadyAsync(CancellationToken cancellationToken) =>
            await _ready.Task.WaitAsync(cancellationToken);

        public ValueTask DrainAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public async ValueTask<ServerRoleHostedComponentHealth> GetHealthAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref _healthObservationCount) == 2)
                SecondHealthQueryEntered.TrySetResult();
            if (BlockHealth)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Health;
        }
    }

    private sealed class RecordingCompletionHostedComponent :
        IServerRoleHostedComponent,
        IServerRoleHostedComponentLifetime
    {
        private readonly TaskCompletionSource _ready =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int CompletionReadCount { get; private set; }
        public int StopCount { get; private set; }
        public int StopFailuresRemaining { get; set; }
        public bool BlockStop { get; set; }
        public Task Completion
        {
            get
            {
                CompletionReadCount++;
                return _completion.Task;
            }
        }

        public void FailCompletion(Exception exception) => _completion.TrySetException(exception);
        public void CompleteNormally() => _completion.TrySetResult();

        public ValueTask StartAsync(ServerRoleHostedComponentContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ready.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public async ValueTask WaitForReadyAsync(CancellationToken cancellationToken) =>
            await _ready.Task.WaitAsync(cancellationToken);

        public ValueTask DrainAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }

        public async ValueTask StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StopCount++;
            if (StopFailuresRemaining > 0)
            {
                StopFailuresRemaining--;
                throw new InvalidOperationException("Injected completion-component stop failure.");
            }
            if (BlockStop)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingHostedComponent(bool signalReady) : IServerRoleHostedComponent
    {
        private readonly TaskCompletionSource _ready =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int StartCount { get; private set; }
        public int ReadinessWaitCount { get; private set; }
        public int DrainCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int DisposeFailuresRemaining { get; set; }
        public bool BlockDrain { get; set; }
        public bool BlockStop { get; set; }
        public bool FailStart { get; set; }
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask StartAsync(ServerRoleHostedComponentContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StartCount++;
            Started.TrySetResult();
            if (FailStart)
                throw new InvalidOperationException("Injected component start failure.");
            if (signalReady)
                _ready.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public async ValueTask WaitForReadyAsync(CancellationToken cancellationToken)
        {
            ReadinessWaitCount++;
            await _ready.Task.WaitAsync(cancellationToken);
        }

        public async ValueTask DrainAsync(CancellationToken cancellationToken)
        {
            DrainCount++;
            if (BlockDrain)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public async ValueTask StopAsync(CancellationToken cancellationToken)
        {
            StopCount++;
            if (BlockStop)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            DisposeCount++;
            if (DisposeFailuresRemaining > 0)
            {
                DisposeFailuresRemaining--;
                throw new InvalidOperationException("Injected disposal failure with secret fixture detail.");
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLifecycleAdapter(string roleId) : IServerRoleLifecycleAdapter
    {
        public string RoleId { get; } = roleId;
        public int DrainCount { get; private set; }
        public int StopCount { get; private set; }
        public int StopFailuresRemaining { get; set; }

        public ValueTask<RoleStartResult> StartAsync(
            ServerRoleManifest manifest,
            RuntimeAssembly assembly,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(new RoleStartResult(true, "Lifecycle fixture reports ready."));
        }

        public ValueTask<RoleLifecycleResult> DrainAsync(
            ServerRoleManifest manifest,
            RuntimeAssembly assembly,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DrainCount++;
            return ValueTask.FromResult(new RoleLifecycleResult(true, "Lifecycle fixture drained."));
        }

        public ValueTask<RoleLifecycleResult> StopAsync(
            ServerRoleManifest manifest,
            RuntimeAssembly assembly,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StopCount++;
            if (StopFailuresRemaining > 0)
            {
                StopFailuresRemaining--;
                return ValueTask.FromResult(new RoleLifecycleResult(false, "Transient fixture stop failure."));
            }
            return ValueTask.FromResult(new RoleLifecycleResult(true, "Lifecycle fixture stopped."));
        }
    }

    private sealed class RecordingRuntimeAdapter(string roleId, bool isReady) : IServerRoleRuntimeAdapter
    {
        public string RoleId { get; } = roleId;
        public RuntimeAssembly? ReceivedAssembly { get; private set; }
        public int StartCount { get; private set; }

        public ValueTask<RoleStartResult> StartAsync(
            ServerRoleManifest manifest,
            RuntimeAssembly assembly,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StartCount++;
            ReceivedAssembly = assembly;
            return ValueTask.FromResult(new RoleStartResult(
                isReady,
                isReady ? "Runtime adapter confirmed readiness." : "Runtime adapter refused readiness."));
        }
    }
}
