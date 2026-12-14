**Status: Execution → FSM_COS → role-adapter composition is CI-verified; current development-source refresh is being revalidated.** The last recorded end-to-end composition proof passed ServerApp CI [#1024](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47999770981) on the earlier source set. ServerApp dependency-refresh commit [`19971b7e`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/19971b7ed2364d731b9fcf7eb4fd0e8f91d1ac1b) advances FSM_Execution, FSM_API, FSM_COS, FSM_UserIO, and MicroBundleDomain to exact `development` snapshots and adds the nested FSM_API source path required by current `Execution.Workflow.csproj`; exact-head CI [#1350](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49214445441) is running. No package publication, production listener, repository-backed artifact verification, or distributed hosting is claimed.
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# Execution Integration Boundary

**Status: Execution → FSM_COS → role-adapter composition and the first meaningful hosted-role integration are CI-verified.** ServerApp CI [#1024](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47999770981) passed on exact development revision `4b45e206d782d15e1c33279d314a7c724884f54a`, including the Execution host and DataWarehouse integration contract checks. The new `BotBuildRegistryRoleComponent` is registered by the host for the exact `serverapp.bot-build-registry` role; its host-owned factory rejects unapproved role IDs. It opens the existing durable file store, reconstructs the DataWarehouse hot catalogue, exposes bounded lookup/register/eligibility operations, reports hot-catalogue availability (not a backing-store probe), drains admitted work, and stops cleanly. Its tests prove registry data is recovered by a new component instance. Pages artifact [#42](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47998829160) passed static manifest validation and upload on page revision `fb4f8a61fcf49f14d9ace001218243ace4dad92d`; deployment was skipped. Neither CI nor Pages proves a production listener, repository-backed artifact delivery path, OS process supervision, or distributed host. ServerApp still submits provisioning workflows to Execution's actual `WorkflowExecutionCoordinator`, composes approved MicroBundle roots through FSM_COS, and passes the returned `RuntimeAssembly` to host-owned role adapters.

## 1. The three jobs are different

A server-role manifest, an FSM_COS runtime manifest, and a Execution workflow definition are three different contracts:

| Contract | Owner | Meaning |
|---|---|---|
| ServerRoleManifest | ServerApp | Which operational server role is requested, its instance identity, server-instance dependencies, and resource requirements |
| RuntimeManifest | FSM_COS | Which versioned MicroBundles should be composed from a host-supplied catalog |
| WorkflowDefinition | Execution | Which sequential, named, host-registered operations should execute for one workflow |

Do not serialize one contract as another or infer one from matching field names.

## 2. Ownership and handoff

```text
ServerRoleManifest
       |
       v
Execution WorkflowExecutionCoordinator
  1. validate role + resolve host-owned definition
  2. compose approved roots through FSM_COS
  3. activate through role-specific host adapter
       |                       |
       |                       +--> WorkflowExecutionContext
       |                            carries only operation ID (JSON)
       v
ServerRoleRuntimeComposer
  RuntimeManifest (separate contract)
  host-supplied IMicroBundleCatalog
       |
       v
FSM_COS FsmCos.Execute
  dependency closure -> Load -> bounded Arbitrate
       |
       v
RuntimeAssembly (live object, host-owned state)
       |
       v
IServerRoleRuntimeAdapter.StartAsync(manifest, assembly)
       |
       v
explicit role readiness -> ServerApp result
```

The first composed workflow host now exists in `ExecutionComposedProvisioningHost`. Its handlers are registered by the host, not selected by client data. `ServerRoleRuntimeComposer` maps a validated `RoleId` to a host-owned `ServerRoleCompositionDefinition`, constructs a separate `RuntimeManifest`, calls `RuntimeExperienceHost.ComposeAndRegister`, and returns the composed assembly. `IServerRoleRuntimeAdapter` receives that assembly and is the host-owned activation seam. Current tests use deterministic in-memory bundles and a fixture adapter; a production runtime adapter remains future work.

- **ServerApp.Core** remains independent of Execution and FSM_COS. It owns operational manifests, dependency planning, capacity placement, and fleet lifecycle contracts.
- **Execution** owns workflow acceptance, sequential execution through explicitly registered handlers, run snapshots, cancellation, and structured workflow outcomes.
- **FSM_COS** owns MicroBundle composition. It resolves and validates a host-supplied catalog and returns a RuntimeAssembly to its host.
- **The ServerApp host/integration layer** connects these contracts. It must not move orchestration into ServerApp.Core or create a second workflow runner.
- **FSM_COS `RuntimeExperienceHost`** retains and selects composition results in host metadata. Its `TryActivate` method does not start execution; only the ServerApp role adapter can establish operational readiness.
- **Execution workflow context** is bounded JSON-only data. A live `RuntimeAssembly` is never serialized into it; the workflow carries only an opaque operation ID, while the host retains the assembly in private per-operation state.

## 3. What current source actually supports

The Execution development source exposes:
- `WorkflowDefinition`: version-1 data-only sequential steps, each naming a handler key.
- `WorkflowHandlerRegistry`: host-owned allowlist of handlers.
- `WorkflowExecutionContext`: bounded JSON inputs and outputs; data values do not grant authority.
- `WorkflowExecutionCoordinator`: accepts a run, starts it once, exposes immutable lifecycle snapshots, and supports cooperative cancellation.
- `WorkflowRunner`: validates the complete definition before handler side effects, executes handlers sequentially, stops after failure, and reports structured outcomes.

Source references:
- [WorkflowDefinition.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/src/Execution.Workflow/WorkflowDefinition.cs)
- [WorkflowHandlerRegistry.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/src/Execution.Workflow/WorkflowHandlerRegistry.cs)
- [WorkflowExecutionContext.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/src/Execution.Workflow/WorkflowExecutionContext.cs)
- [WorkflowRunner.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/src/Execution.Workflow/WorkflowRunner.cs)
- [WorkflowExecutionCoordinator.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/src/Execution.Workflow/WorkflowExecutionCoordinator.cs)
- [Execution architecture](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/blob/development/docs/ARCHITECTURE.md)

FSM_COS source exposes `FsmCos.Execute` / `TryExecute`, `RuntimeManifest`, and `RuntimeAssembly`. The assembly contains composed MicroBundles; it is not itself a started server process or a Execution workflow. See [FsmCos.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/development/src/FSM_COS/FsmCos.cs), [RuntimeManifest.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/development/src/FSM_COS/RuntimeManifest.cs), and [RuntimeAssembly.cs](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/development/src/FSM_COS/RuntimeAssembly.cs).

## 4. Implemented composed workflow proof

`ExecutionComposedProvisioningHost` submits a fixed, host-authored workflow with three sequential steps:

1. **Validate role:** validate and snapshot the operational manifest, resolve the approved role definition, and require a registered runtime adapter.
2. **Compose runtime:** construct a new FSM_COS `RuntimeManifest` from the approved root list and a host-assigned runtime ID; compose through the injected `IFsmCos` instance, which owns its host-supplied `IMicroBundleCatalog`.
3. **Activate role:** select the composed assembly in FSM_COS host metadata, pass the live `RuntimeAssembly` to the registered `IServerRoleRuntimeAdapter`, and report `Ready` only when the adapter returns `IsReady=true`.

The role definition catalog is host-owned and maps exact `RoleId` values to immutable root bundle/version requests. The client-facing `ServerRoleManifest` contains no bundle IDs, type names, assembly paths, or executable workflow steps. This prevents a provisioning request from choosing arbitrary MicroBundles or handlers.

The Execution workflow context contains only a GUID correlation value. Live `RuntimeAssembly` references remain in a private host operation dictionary because Execution context is explicitly bounded JSON data, not an object transport or runtime container.

Contract checks use the actual Execution coordinator and FSM_COS implementation with in-memory fixtures. They prove that a dependency loads before its requested root, the composed assembly reaches the role adapter, missing bundle composition prevents activation, and a not-ready adapter fails the workflow. The older simple `ExecutionProvisioningHost` remains a Core-only adapter fixture path; `ExecutionComposedProvisioningHost` is the integration path that exercises the full composition handoff.

Execution workflow success means every registered step completed. ServerApp's `Ready` state is written only after the role adapter confirms readiness. FSM_COS registry selection is metadata, not execution. Neither a successful composition nor a successful workflow proves a production listener, health endpoint, or distributed host.

## 5. Dependency and build strategy

Both Execution and FSM_COS are built from pinned source; no new NuGet package is required or published. CI checks out these exact revisions:

| Repository | Commit |
|---|---|
| [Execution](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution) | `12209c84dc9432b7585ba82bb199808dcca658b3` |
| [FSM_COS](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS) | `1c6eed1eb59fb29a31db937c9b09d45c719cf38a` |
| [FSM_API](https://github.com/TrentBest/FSM_API) | `10357ca26470d7a2e72c7107f093b6b83210bfb1` |
| [FSM_UserIO](https://github.com/TrentBest/FSM_UserIO) | `b47915da1570dd77d2cc618920347677cea9df6f` |
| [MicroBundleDomain](https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain) | `42afaa644a5dd036bcc3cce0477d14883593f339` |

FSM_COS source mode expects the sibling directory name `_deps/TheSingularityWorkshop.MicroBundleDomain`; the CI checkout uses that exact name. The host project references `_deps/FSM_Execution/src/Execution.Workflow/Execution.Workflow.csproj` and `_deps/FSM_COS/src/FSM_COS/FSM_COS.csproj`. Build with `-p:WorkshopUseRepositorySources=true` so FSM_COS uses the pinned FSM_API, FSM_UserIO, and MicroBundleDomain source projects instead of package references. Current `Execution.Workflow.csproj` also resolves FSM_API from `_deps/FSM_Execution/fsm-api/FSM_API/FSM_API.csproj`; CI checks out the same exact FSM_API SHA in that nested path and in the sibling `_deps/FSM_API` path used by FSM_COS.

For a local checkout from the ServerApp repository root:

```bash
git clone https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution.git _deps/FSM_Execution
git -C _deps/FSM_Execution checkout 12209c84dc9432b7585ba82bb199808dcca658b3
git clone https://github.com/TrentBest/FSM_API.git _deps/FSM_Execution/fsm-api
git -C _deps/FSM_Execution/fsm-api checkout 10357ca26470d7a2e72c7107f093b6b83210bfb1
git clone https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS.git _deps/FSM_COS
git -C _deps/FSM_COS checkout 1c6eed1eb59fb29a31db937c9b09d45c719cf38a
git clone https://github.com/TrentBest/FSM_API.git _deps/FSM_API
git -C _deps/FSM_API checkout 10357ca26470d7a2e72c7107f093b6b83210bfb1
git clone https://github.com/TrentBest/FSM_UserIO.git _deps/FSM_UserIO
git -C _deps/FSM_UserIO checkout b47915da1570dd77d2cc618920347677cea9df6f
git clone https://github.com/TrentBest/TheSingularityWorkshop.MicroBundleDomain.git _deps/TheSingularityWorkshop.MicroBundleDomain
git -C _deps/TheSingularityWorkshop.MicroBundleDomain checkout 42afaa644a5dd036bcc3cce0477d14883593f339
dotnet build src/ServerApp.ExecutionHost/ServerApp.ExecutionHost.csproj --configuration Release -p:WorkshopUseRepositorySources=true
dotnet run --project tests/ServerApp.ExecutionHost.ContractChecks/ServerApp.ExecutionHost.ContractChecks.csproj --configuration Release -p:WorkshopUseRepositorySources=true
```

A floating branch checkout is not acceptable verification. `ServerApp.Core` remains independent of Execution and FSM_COS. The earlier pinned-source build recorded documentation/compiler warnings in FSM_API and FSM_COS. The current development-source refresh is re-establishing that warning baseline under CI #1350; package publication remains unauthorized. No package publication is authorized.



## 6. Run-correlated host observations

`ExecutionComposedProvisioningHost` now accepts an optional `IServerRoleExecutionObserver`. It emits immutable `ServerRoleExecutionObservation` records with the authoritative Execution `RunId`, a per-operation monotonic sequence, timestamp, phase/status, and optional exact runtime/bundle identity.

The current observation seam reports:
- workflow accepted, started, terminal result, and accepted cancellation;
- composition started, succeeded, failed, or cancelled;
- one `bundle / loaded` observation for each exact `RuntimeAssembly.LoadedBundles` member, using its actual `Id` and `Descriptor.Version`;
- role-adapter invocation started and completed-ready/completed-not-ready/failed, at the actual `IServerRoleRuntimeAdapter.StartAsync` call boundary.

**Important evidence boundary:** `bundle / loaded` means the object is present in the composed assembly. It does not mean that bundle code, a provider, or any handler was invoked. The `role-adapter` event proves only that ServerApp invoked its registered role adapter; it does not identify which MicroBundle capabilities the adapter subsequently called. Per-provider invocation evidence still requires instrumentation at the real dispatcher/handler call sites. No provider IDs are fabricated.

The observer remains optional. Observer exceptions are swallowed and cannot change provisioning outcomes or cleanup. `FileServerRoleExecutionObserver` in `ServerApp.FileStore` is the first durable adapter: it accepts observations through a bounded non-blocking channel, writes newline-delimited JSON through one writer, flushes each record to disk, drains accepted records during `DisposeAsync`, exposes a dropped-observation counter, and discards only an incomplete final line when reopened. One observer instance must own a journal path at a time. A successful `OnObservation` enqueue is not itself a durability receipt; accepted records cross the durability barrier when the writer flushes, and shutdown must await disposal. Queue overflow is counted rather than blocking the workflow host. This is opt-in: the host composition root must construct the observer and pass it to `ExecutionComposedProvisioningHost`. It is not yet a transactional audit participant, a query API, or a provider-level invocation ledger.

Contract checks verify RunId correlation, monotonic sequence, exact loaded bundle identity, the role-adapter invocation boundary, and the absence of fabricated per-bundle invocation events. File-store contract checks prove observation recovery after disposal/reopen and repair of an incomplete trailing record.

## 8. Active role lifetime and graceful stop

Provisioning success and role lifetime are separate concerns. Execution workflow success means the registered role adapter confirmed readiness; it does not mean the role has stopped. A lifecycle-capable role therefore retains its `InstanceId` reservation after the provisioning workflow completes.

The host recognizes an optional `IServerRoleLifecycleAdapter` capability for roles that support explicit drain and stop. Its state sequence is:

```text
Running → Draining → Drained → Stopping → Stopped
```

- `DrainRoleAsync(runId)` asks the role adapter to stop accepting new work and wait for in-flight work.
- `StopRoleAsync(runId)` drains first when necessary, then requires an explicit successful stop result.
- A failed drain returns to `Running`; a failed stop remains `Drained` and can be retried.
- The runtime assembly and instance reservation remain held until stop is confirmed.
- Only after confirmation does the host remove the FSM_COS registry entry, clear its retained assembly reference, and release the instance reservation.
- Host disposal attempts to stop active roles that implement the lifecycle contract.
- Non-lifecycle adapters do not receive an invented stop operation; their successful reservations remain held for the lifetime of the host.

The reusable `InProcessServerRoleRuntimeAdapter` hosts only one pre-registered `IServerRoleHostedComponentFactory` for its exact `RoleId`. Client manifests cannot select factories, CLR types, assembly paths, shell commands, or downloaded executable code. Components receive a host-created context with the validated manifest and live `RuntimeAssembly`. Startup requires an explicit readiness signal and a configured deadline; drain and stop have bounded deadlines (30 seconds by default).

The adapter tracks component stop confirmation separately from disposal. If stop succeeds but disposal fails, retry attempts disposal without stopping the component a second time. Startup failure/cancellation also runs bounded cleanup; if cleanup cannot be confirmed, the host retains the lifecycle and instance reservation so cleanup can be retried.

Contract checks cover duplicate active-instance admission, reservation retention through failed stop, release only after confirmed stop, explicit readiness, readiness timeout, startup failure, cancellation during readiness, drain timeout/retry, and stop timeout/retry.

**Evidence status:** lifecycle source and contract checks have been selectively ported from PR #23 to `development`. Exact-head ServerApp CI [#868](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47694363637) passed at `9229ca4378c247b35587b0be5758f1a10e8eb8c6`; current development-tip CI [#873](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47700270146) also passed at `344d4eb8ea014032edf85cd146a69e7b234d575d`. These verify the in-process contract checks, including identity validation across Start/Drain/Stop. The adapter remains in-process and uses deterministic fixtures; it does not provide OS child-process supervision, durable restart/reconciliation, arbitrary bundle unloading, or production role hosting.

## 7. Non-goals of the first proof

The current proof does not establish a distributed queue, durable cross-process workflow store, remote command execution, production server listener, repository-backed artifact acquisition, content-hash verification, arbitrary assembly loading, hardware reservation, GPU-aware placement, multi-host scheduling, live health monitoring, role stop/unload, migration, or production deployment. FSM_COS's current catalog is an in-process resolution contract; it does not download or verify artifact bytes. A future repository adapter must preserve BundleId + Version + ContentHash and prove retrieval, verification, and materialization separately before composition.

## 7. Progress gate

- [x] Execution selected as the mandatory workflow execution substrate.
- [x] Actual Execution and FSM_COS source boundaries inspected.
- [x] ServerApp integration tracked in [issue #1](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/1).
- [x] Exact Execution source dependency pinned in CI and local build instructions.
- [x] Host integration project calls the actual Execution coordinator and registered-handler APIs.
- [x] Contract checks cover ready, failed/not-ready, duplicate pending instance, cancellation before start, and cooperative cancellation while a role handler is running.
- [x] FSM_COS composition handoff implemented through a separate host-owned RuntimeManifest and approved role-definition catalog.
- [x] RuntimeAssembly passed to an explicit ServerApp role adapter; Execution workflow context carries only an opaque operation ID.
- [x] Optional run-correlated observer reports workflow/composition lifecycle, exact loaded bundle identities, and role-adapter invocation without conflating loaded membership with provider execution.
- [ ] Instrument individual provider/handler dispatch call sites so dashboards can distinguish actual per-provider invocation from bundle loading and role-adapter activation.
- [x] Contract fixtures prove dependency-first composition, assembly handoff, composition failure preventing activation, and readiness gating.
- [x] Historical integration CI run [#77](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/41332223051) passed for ServerApp commit `aa65513a04269149ca7cb91266352d98f49e527f` with all five exact source dependencies pinned.
- [x] ServerApp CI [run #414](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/45565758909) passed on exact development revision `c34b1432952be35fffff651315f186803939b1c3`; its successful steps include the pinned Execution host integration build and contract checks. This verifies the in-process contract fixtures and pinned source combination, not a production listener, repository-backed artifact service, or distributed host.
- [x] Core contract checks passed 23/23; the Execution/FSM_COS host contract-check executable passed.
- [ ] Replace the in-memory MicroBundle catalog and fixture role adapter with trusted repository-backed artifacts and a real server role host.

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="200" /></p>
