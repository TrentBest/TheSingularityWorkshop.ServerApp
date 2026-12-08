# Hosted Bot-Build Registry Role

**Role ID:** `serverapp.bot-build-registry`  
**Implementation:** `src/ServerApp.DataWarehouse/BotBuildRegistryRoleComponent.cs`  
**Maturity:** Source-implemented and CI-verified in-process role component; not a network service.

## Purpose and ownership

The bot-build registry is the first concrete domain component hosted through ServerApp's allowlisted in-process role adapter. It composes three existing responsibilities without merging their ownership:

- `FileBotBuildRegistryStore` is the durable source of truth. It owns checksummed journal/checkpoint persistence and revision compare-and-swap.
- `DurableBotBuildRegistry` coordinates durable commits and publishes a replacement hot catalogue only after the store confirms the commit.
- `DataWarehouseBotBuildCatalog` is the process-local lookup shelf reconstructed from the durable snapshot. It is not the durable store.

The hosted component is a thin ServerApp adapter around those contracts. It does not implement a second persistence engine, expose a public endpoint, or execute client-supplied code.

## Host-owned registration

The host constructs `BotBuildRegistryRoleComponentFactory` with:

| Setting | Meaning |
|---|---|
| `directoryPath` | Host-selected directory for the registry journal/checkpoint |
| `capacity` | Maximum registrations in the hot catalogue |
| `pageSize` | DataWarehouse shelf page size |
| `maximumInFlight` | Maximum concurrent admitted component operations |

Example factory construction:

```csharp
var factory = new BotBuildRegistryRoleComponentFactory(
    directoryPath: Path.Combine(hostDataRoot, "bot-build-registry"),
    capacity: 50_000,
    pageSize: 4096,
    maximumInFlight: 32);

var adapter = new InProcessServerRoleRuntimeAdapter(
    factory,
    readinessTimeout: TimeSpan.FromSeconds(10));
```

The host registers that adapter in its trusted role-adapter collection. The factory advertises exactly `serverapp.bot-build-registry` and rejects a context whose manifest requests another role ID. The client manifest cannot choose the factory, storage path, capacity, page size, or in-flight limit.

The common component context includes the host-composed `RuntimeAssembly`, but this component does not load or execute assemblies from it. Its work is precompiled and host-registered.

## Startup and readiness

1. The role adapter invokes the factory after validating the role identity.
2. `StartAsync` opens `FileBotBuildRegistryStore` and calls `DurableBotBuildRegistry.OpenAsync`.
3. The durable store loads and validates its checkpoint/journal; the DataWarehouse hot catalogue is reconstructed from the resulting snapshot.
4. `WaitForReadyAsync` confirms that the opened registry revision is accessible before the adapter reports Ready.

A failed store load prevents readiness. Unknown schema versions and complete malformed frames fail closed under the file-store contract.

## Bounded operations

The component exposes three operations, each protected by a `ServerRoleHostedWorkAdmission` lease:

- `FindBuildAsync(botIdentityId, buildId)` performs an exact identity/build lookup.
- `RegisterBuildAsync(build, eligibility)` commits a new immutable build before publishing the replacement hot catalogue.
- `SetEligibilityAsync(botIdentityId, buildId, eligibility)` persists the eligibility change before publishing it.

Admission is non-queueing. When the configured in-flight limit is reached, or admission has been closed, a new operation is rejected immediately and the rejection counter advances. The underlying durable registry serializes mutations and returns a non-committed result on a revision conflict; this component does not silently retry or substitute another build.

## Health, drain, and stop

- **Readiness** means the registry opened and its current revision can be read.
- **Health** reports whether the in-memory DataWarehouse catalogue is available and exposes its revision. It does not actively probe the backing file store; backing-store failures surface through the actual read/write operation results.
- **Drain** permanently closes admission and waits for every previously admitted work lease to be released. A cancelled/timed-out drain leaves admission closed and can be retried.
- **Stop** repeats the drain barrier safely, marks the component stopped, and disposes the hot catalogue. Repeated stop/dispose calls are safe.

These are cooperative in-process lifecycle guarantees. They do not terminate an OS process or force an uncooperative operation to stop.

## Restart and durability boundary

A newly created component instance opens the same host-selected directory and reconstructs the registry from its durable checkpoint/journal. The contract suite verifies that a committed build and eligibility update survive component stop and new-instance startup.

This is **registry-data recovery**, not active-role lifecycle recovery. ServerApp does not yet persist active role reservations, reconstruct all running roles after a host process restart, or provide a distributed scheduler. The role is not an aggregate/event store for arbitrary domains and does not claim shared/network filesystem guarantees.

## Verification

The DataWarehouse integration contract suite exercises:

- factory rejection of a client-selected, unapproved role ID;
- start, explicit readiness, and hot-catalogue health;
- durable registration, eligibility update, and exact-build lookup;
- bounded admission, closure, rejection, and work counters;
- idempotent stop and unhealthy status after stop;
- recovery of the committed registry data in a new component instance.

Exact-head ServerApp CI [#1024](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47999770981) passed on source revision `4b45e206d782d15e1c33279d314a7c724884f54a`, including the DataWarehouse build and contract checks, file-store durability checks, and Execution-host checks.

## Explicit non-goals

- No HTTP, RPC, or public operations endpoint.
- No OS child-process launch or downloaded assembly execution.
- No distributed broker, scheduler, multi-host registry, or replication.
- No general-purpose domain aggregate/event persistence.
- No active-role restart/reconciliation or production deployment.
