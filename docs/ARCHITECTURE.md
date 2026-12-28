<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# ServerApp Architecture

## 1. Purpose

ServerApp is the Workshop's **host platform for the operations, persistence, and governance of approved server roles and remote-compute sessions**. It turns host-approved intent into observable, controlled capability: validate bounded requests, resolve role definitions and dependencies, plan capacity, coordinate composition and workflow execution through their owning systems, activate approved adapters, establish readiness, and own the host-side operational and persistence boundary. The manifest-driven fleet is the long-range product direction; current maturity and evidence are recorded in the [ServerApp Domain Charter](SERVERAPP_DOMAIN_CHARTER.md).

The target is rapid, repeatable provisioning: provide a validated manifest, resolve its dependencies and resource requirements, place it on suitable capacity, activate it, and report readiness. "Instantaneous" is a design aspiration to quantify, not a performance claim. Startup, placement, warm-pool reuse, dependency readiness, and time-to-first-use must be measured independently.

ServerApp is not one monolithic backend. It coordinates a fleet of distinct server roles with explicit ownership and trust boundaries. The domain charter is authoritative for the current capability/evidence matrix; this architecture document describes the broader model and proof sequence.

## 2. System responsibilities

| System | Established or intended responsibility |
|---|---|
| FSM_COS | Composition kernel: resolves/validates a host-supplied MicroBundle catalog, composes dependencies, performs bounded arbitration, and returns a RuntimeAssembly. |
| FSM_API | State/context and process-group execution primitives. Do not create a competing semantic tick or heartbeat. |
| FSM_Execution | Owns the ServerApp provisioning workflow lifecycle through the source-pinned host integration. It does not compose FSM_COS runtimes. |
| AnyApp | Desktop host and desktop presentation. |
| WebApp | Browser-facing host and browser presentation; independent of desktop AnyApp. |
| ServerApp | Host-side provisioning, policy, persistence, role operations, capacity planning, and bounded routing; production hosting and distributed fleet operation remain future capabilities. |
| Renderer | Reduce the amount of server-side work required to communicate visual state; exact protocol and ownership must be proven against the Renderer implementation. |
| Domains | Provide external-facing domain facades for Experiences, including creator-selected presentation such as a shop-like facade. A domain is not merely a server address. |
| Experience | The hosted interactive content/stateful world. It must remain distinct from the infrastructure that hosts it. |

## 3. Server fleet model

Server roles are independently defined and may be deployed separately, co-located when safe, or scaled horizontally. The following is the current product vision, not a claim that these services exist yet.

### 3.1 Landing-experience hosts

A landing host serves the player's entry experience and the transfer points to other experiences. The default presentation may be a garden, but the landing experience is not restricted to that aesthetic. A maze, for example, could make players navigate to discover its gates or portals.

A valid landing experience must clearly denote and provide interactable access to these required destinations:

- **Social**
- **Settings**
- **Hangouts**
- **Exit**
- **Domains**
- **Workshop**

These are semantic destinations, not necessarily six fixed visual buttons. They must be discoverable and operable as interactables in the experience. A maze or other creative layout may change how players find them, but may not silently omit or make required destinations inaccessible. Each transfer point changes the active experience/context through an explicit transition contract.

Landing hosts may host many landing experiences when their measured resource profiles fit. Additional hosts are provisioned and traffic redistributed when capacity or latency targets require it.

### 3.2 Small dedicated platform services

The vision includes separately rentable, low-cost service roles such as:

- Settings server
- Social server
- Hangouts server
- Chat server
- Private-business server

These roles should have small, explicit contracts and resource profiles. A low monthly rental is a product goal, not a current price or cost guarantee. Co-location is permitted only when isolation, security, availability, and resource contention remain acceptable.

### 3.3 Workshop and Singularity Central Station

The Workshop is envisioned as an entangled, persistent set of server domains. Singularity Central Station is its navigation/coordination hub: each platform is presented as a train leading to a specific domain. The station and its domains are themselves persistent and entangled rather than disposable landing pages.

This requires explicit identity, domain discovery, authorization, persistence ownership, and transition semantics. The train metaphor is presentation; the underlying platform/domain contract must remain machine-readable and stable.

### 3.4 Domain facades

Domains expose the external facade for Experiences. A creator can select a facade style permitted by the domain—for example, a shop-like presentation. The domain governs what facade capabilities are available and how an Experience is discovered or entered.

Keep these concepts separate:
- Experience: the interactive content and its runtime state.
- Domain: the externally visible identity, policy, and facade.
- Host/server: the compute and service capacity running the relevant workload.
- Manifest: the declared role, dependencies, configuration, and resource requirements used to provision it.

### 3.5 Authentication and client communication path

The proposed login path deliberately separates credential intake, authentication, and ongoing client traffic:

1. A **login/broker server** receives the client's login request and forwards the necessary request data to the authentication authority over a protected service-to-service channel.
2. The **authentication server** validates credentials and policy. The broker must not become a second authentication authority or make approval decisions itself.
3. On approval, the authentication authority issues or authorizes a scoped token. The client receives the token and the permitted communication endpoint/channel details through a defined secure protocol.
4. The client connects to a **client I/O gateway** dedicated to processing inbound and outbound client messages.
5. The gateway routes messages to the responsible experience or platform service based on authenticated identity, session, domain, and workload ownership. It acts as a bounded message intermediary—not as an arbitrary command relay.

Token format, lifetime, audience, revocation, transport, channel negotiation, and service-to-service authentication are open security design items. Never forward raw credentials broadly or trust client-supplied routing claims.

The client I/O gateway can scale horizontally so client communication does not bottleneck on a single process. Gateway scaling and Experience compute scaling are separate dimensions.

### 3.6 Persistent-universe and Experience compute fleet

Persistent universes and MMORPG-like Experiences may require multiple compute hosts. ServerApp should provision enough capacity for current demand, distribute players/workloads, and avoid concentrating too many players in one simulation area or process.

The scheduler should consider more than total player count: spatial density, interaction locality, simulation cost, latency, state ownership, memory, CPU/GPU capability, and migration cost may all matter. Splitting a world across hosts introduces consistency, handoff, authority, and network-boundary problems that must be designed explicitly.

A server may host multiple Experiences when their combined measured profiles fit within its resource and isolation budgets. Otherwise, ServerApp should place or activate another host and distribute work. Scale-out and scale-in policies, warm pools, and minimum capacity are future measurable decisions.

### 3.7 Rendering and delta-delivery servers

A rendering-server role is envisioned to generate image frames, compare successive frames, and transmit a delta when its encoded representation is smaller than sending the complete image. The decision must include framing, compression, transport overhead, decode cost, and recovery/keyframe rules; comparing raw pixel differences alone is not enough.

Renderer is expected to reduce the work the server must perform and/or transmit. This is a promising architectural advantage, but its exact savings must be measured against a defined baseline and workload. Rendering, simulation, and client I/O should be separable roles so they can scale independently when evidence supports it.

## 4. Manifest-driven provisioning

The central operating model is:

1. Receive a role manifest.
2. Validate its schema, signature/provenance, authorization, version, and policy.
3. Resolve required MicroBundles, service dependencies, hardware capabilities, and resource constraints.
4. Select a host or capacity pool.
5. Materialize only trusted, verified artifacts; preserve BundleId + Version + ContentHash identity.
6. Compose through FSM_COS where composition is required.
7. Start the role through its declared host/runtime adapter.
8. Establish health/readiness and register the instance with routing/discovery.
9. Scale, drain, migrate, or retire it according to explicit policy.

The manifest must be declarative and bounded. It describes an approved role and configuration; it must not be an unrestricted shell script or arbitrary code-loading escape hatch. Artifact retrieval, hash validation, trusted materialization, composition, and execution are separate stages with separate evidence.

The intended experience is that adding a new capability is primarily a matter of supplying a validated manifest and satisfying its declared dependencies—not weeks of bespoke server engineering. The platform still needs reusable role adapters, security policy, compatible artifacts, capacity, and operational controls. Provisioning latency must be benchmarked from request acceptance through readiness.

## 5. Hardware proximity and efficiency hypothesis

The design goal is to place computation as close to the server hardware as practical while preserving portability, isolation, and safety. Manifests and scheduling should expose capability requirements so the fleet can select suitable CPU, memory, storage, network, and accelerator resources without embedding hardware-specific assumptions into Experience semantics.

An early estimate of **30% computational/energy savings** has been proposed for the Workshop technology. This is an unverified hypothesis, not a measured result or commitment. Validation requires representative workloads, a documented baseline, equivalent output/quality, repeatable runs, and separate reporting of compute, memory, network, and energy. Renderer-driven reductions should be measured independently from other optimizations.

## 6. Architectural invariants

- FSM_COS remains the composition kernel. Composition success does not prove a workload is running or healthy.
- FSM_API remains the state/context/process-group primitive; do not invent a second semantic clock.
- ServerApp provisions and operates server roles; it does not absorb every service into one process or own semantics that belong to Experience, Domain, Renderer, or other packages.
- AnyApp, WebApp, and ServerApp are distinct host manifestations with explicit contracts; WebApp must not require a desktop AnyApp process.
- Preserve artifact identity as BundleId + Version + ContentHash. Verify provenance and content before materialization or composition.
- Treat all client input as untrusted. Enforce authentication, authorization, bounded payloads, rate/resource limits, and explicit routing.
- Distinguish requested, accepted, authenticated, authorized, placed, composed, starting, ready, running, draining, completed, failed, and disconnected states where applicable.
- Co-location is a scheduler decision constrained by measured capacity and isolation—not an assumption that all roles should share one server.
- Do not claim persistence, horizontal scaling, migration, automatic provisioning, or energy savings until implemented and tested.

## 7. First proof sequence

The first executable slice should prove the platform's differentiator without prematurely implementing the whole fleet:

1. Define a versioned, validated **server-role manifest** with a narrow initial role and explicit resource/dependency declarations.
2. Build a local provisioning path that validates the manifest, resolves a known role adapter, starts it, and reports readiness/failure.
3. Demonstrate a second instance or role can be provisioned from a separate manifest without bespoke host code.
4. Add resource accounting and a deterministic placement decision before attempting distributed scheduling.
5. Add authenticated service registration and bounded message routing as a separate vertical slice.
6. Only then prove horizontal scale-out and client routing across multiple instances.
7. Add performance/energy benchmarks, including a Renderer delta-delivery comparison, with a documented baseline.

The first role should be selected to minimize external dependencies while proving manifest-to-ready behavior. Do not begin with production authentication, a persistent MMORPG, or a full fleet scheduler as one indivisible milestone.

## 8. First local provisioning slice

A first source implementation now exists under `src/ServerApp.Core` and `src/ServerApp.Cli`. It defines a version-1 server-role manifest, bounded validation, an explicit registered role-adapter interface, and a local provisioning coordinator that reports readiness only when the adapter reports ready. The sample `diagnostic.ready` adapter is in-process and opens no network listener.

A dependency-free contract-check executable is under `tests/ServerApp.ContractChecks`. `ServerApp.ExecutionHost` now has a composed path that submits a fixed three-step workflow to Execution's actual `WorkflowExecutionCoordinator`: validate a host-approved role definition, compose a separate `RuntimeManifest` through FSM_COS, and pass the resulting `RuntimeAssembly` to an `IServerRoleRuntimeAdapter`. The role-to-root mapping is host-owned; the client `ServerRoleManifest` cannot select bundle IDs or handler keys. Execution's bounded JSON context carries only an opaque operation ID; the live assembly remains in host-owned state. Contract fixtures prove dependency-first composition, composition failure preventing activation, and Ready only after the role adapter confirms readiness. CI pins Execution, FSM_COS, FSM_API, FSM_UserIO, and MicroBundleDomain source commits and builds in FSM_COS repository-source mode. The latest ServerApp CI run [#47478957519](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47478957519) passed against commit `365ca7951af093ec874e3e26aed2933301576551`. It built the Core/CLI, Economy, DataWarehouse, machine-report, and Execution host integrations, then passed Core, DataWarehouse integration, file-store durability, and Execution host contract checks. This is deterministic source-build and contract evidence; it is not evidence of a listening production host. The fixtures still do not prove trusted repository artifact retrieval/hash verification or production server hosting. The first slice checks declared dependencies against previously Ready instance IDs in the same in-process coordinator. `ProvisioningPlanBuilder` validates closed batches, rejects missing/self/cyclic dependencies, and creates a deterministic topological order. `BatchProvisioningCoordinator` activates that order sequentially, skips dependents after prerequisite failure, and continues independent branches. These remain in-process proofs: they do not reserve hardware, persist instances, schedule across hosts, load arbitrary code, or create a production server. See [Server Role Manifest](SERVER_ROLE_MANIFEST.md).

### 8.1 Deterministic host-capacity placement proof

`HostPlacementPlanner` consumes the validated topological order and a supplied snapshot of host CPU/memory capacity. It uses stable first-fit placement across hosts ordered by ordinal HostId, accounts for already assigned resources, and returns remaining capacity plus any unplaced instances. Invalid host profiles or invalid manifest plans fail closed before placements are emitted.

This is only an in-memory placement calculation. It does not reserve hardware, mutate host records, provision infrastructure, schedule distributed workloads, or account for GPU, network, storage, tenancy isolation, locality, or migration cost. Those signals belong in later measured scheduling contracts.

### 8.2 Composed-role lifecycle and in-process hosted component

The Execution-composed host now retains the `InstanceId` reservation and live `RuntimeAssembly` after provisioning succeeds. Provisioning readiness and role lifetime are separate: a successful workflow does not release the role or its reservation.

Lifecycle-capable adapters implement `IServerRoleLifecycleAdapter` and expose an explicit sequence:

```text
Running → Draining → Drained → Stopping → Stopped
```

- Drain stops admission of new role work and waits for the adapter's drain contract.
- Stop drains first when necessary and requires an explicit successful stop result.
- A failed drain returns to Running; a failed stop remains Drained and can be retried.
- The assembly and instance reservation remain held until stop is confirmed.
- Only after confirmation does the host remove FSM_COS registry metadata and release the pending instance reservation.
- Adapters without the lifecycle capability do not receive an invented stop operation.

The first reusable adapter, `InProcessServerRoleRuntimeAdapter`, accepts exactly one host-registered `IServerRoleHostedComponentFactory` for its `RoleId`. It validates the manifest's `RoleId` at startup and again on drain/stop, so a lifecycle request for another role cannot act on the component registered under this adapter. Components are precompiled and run in the ServerApp process. Startup requires an explicit readiness signal and configured deadline; drain and stop are bounded (30 seconds by default). Startup failure and cancellation trigger cleanup; failed cleanup retains the lifecycle handle and reservation for retry. Stop confirmation is tracked separately from disposal so a disposal retry does not stop the component twice.

This is not OS child-process supervision, durable active-role recovery, arbitrary downloaded assembly loading, or a production listener. The active-component registry is in memory and does not survive host restart. Exact-head ServerApp CI [#868](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47694363637) passed the lifecycle contract suite at `9229ca4378c247b35587b0be5758f1a10e8eb8c6`; current development-tip CI [#876](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47704739568) also passed at `84c950e3e177b589c84fb19ecd8a027639dc606c`. See [Execution Integration Boundary](EXECUTION_INTEGRATION.md) and [ServerApp Domain Charter](SERVERAPP_DOMAIN_CHARTER.md).

## 9. Maturity and open engineering questions

Current status: **CI-verified in-process host composition and lifecycle contracts, with production server hosting still unimplemented**. ServerApp CI #876 passed at exact development tip `84c950e3e177b589c84fb19ecd8a027639dc606c`; CI #868 separately verified the expanded lifecycle contract slice. The proofs use deterministic fixtures and do not establish a production listener, durable active-role restart/reconciliation, OS child-process supervision, trusted artifact delivery, distributed scheduling, or production security posture. No network server, API, authentication authority, token protocol, trusted repository artifact resolver, database, distributed scheduler, rendering transport, deployment workflow, or production security posture is established yet.

Key questions to resolve through design and small proofs:
- What is the first manifest schema and versioning/compatibility policy?
- Which role adapter is the first proof?
- What is the authoritative identity/session service and token trust model?
- What is the state ownership and handoff model for persistent Experiences?
- Which scheduling signals and SLOs govern placement and scale-out?
- What is the Renderer frame/delta wire format and keyframe/recovery behavior?
- What isolation boundary is required between tenants and co-located roles?
- What are the measured startup, readiness, throughput, latency, and energy targets?

The owner retains control over release, NuGet publication, production deployment, and public exposure. No such authorization is implied by this architecture.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>


## 12. Creator-owned hosting and the open Experience network

ServerApp is the server-side counterpart to AnyApp: a manifest-driven host that makes it practical for a creator to deploy, operate, update, and scale their own Experiences on hardware they control. This is a product direction and architecture contract; it is not a claim that one-click installation, public ingress, automatic router configuration, production multi-host replication, or a turnkey creator control plane is already complete.

### 12.1 Creator-owned deployment

The creator should be able to choose an appropriate hosting target:

- A machine they own (desktop, workstation, home server, or dedicated server).
- A rented virtual or physical server from a provider they choose.
- An approved community or creator-network host, when they explicitly opt in.
- A multi-node deployment spanning more than one of these locations.

The creator retains control over the Experience, its data, its domain identity, its audience relationship, and its hosting choice. The network may provide discovery, rendezvous, federation, and optional shared services; it must not make the creator dependent on a central Workshop-operated host to keep an independently deployable Experience running.

The first-run path should be manifest-led and understandable: install or launch ServerApp, select/import an approved Experience manifest, verify its pinned MicroBundle dependency closure, configure identity and access, select storage and backup policy, validate host/network prerequisites, start the service, and receive a clear readiness result plus a shareable endpoint/domain configuration. Updates must be staged, verified, and reversible; the host must not execute arbitrary manifest-provided shell commands or untrusted bundles.

### 12.2 MicroBundleRepository and Experience supply chain

MicroBundleRepository is the artifact distribution and retrieval substrate, not the creator's application host and not a substitute for trust policy. A creator-hosted ServerApp instance should be able to:

1. Retrieve an Experience's exact approved MicroBundle addresses.
2. Verify immutable content hashes and the complete dependency closure.
3. Apply publisher/provenance and host authorization policy before materialization.
4. Cache verified artifacts locally so a creator can continue operating independently of the original distribution endpoint, subject to licensing and revocation policy.
5. stage upgrades side-by-side, validate compatibility, activate deliberately, and roll back to a previously approved deployment.
6. Serve approved Experience artifacts to authorized clients or peer hosts without exposing arbitrary filesystem paths or turning the repository into an unrestricted executable-code endpoint.

The host owns deployment policy, secrets, local storage, process lifecycle, network exposure, and operational evidence. Experience/domain semantics remain with their owning repositories. A MicroBundle content hash proves byte identity, not publisher authenticity; trust roots, signing, approval, revocation, and key rotation must be explicit.

### 12.3 Independence and federation

The ad hoc creator network should be federated rather than a mandatory centralized hosting tier. Creators can publish discovery metadata or opt into network indexing while retaining the ability to distribute a direct link and operate independently. Federation must distinguish:
- discovery metadata from authoritative Experience state;
- creator identity and domain ownership from hosting-provider identity;
- public content from private data and secrets;
- peer availability from authority to mutate a hosted world;
- artifact replication from permission to execute an artifact.

No creator's private data, secrets, audience list, or Experience state should be copied to another node merely because it participates in discovery. Federation and replication are opt-in, scoped, auditable, and revocable.

### 12.4 Deployment and operations experience

The control plane should progressively automate hardware/resource assessment, port and reverse-proxy guidance, TLS/domain setup, storage selection, backup scheduling, health checks, safe updates, restore drills, and capacity recommendations. Where a provider-specific action cannot be performed safely or portably, ServerApp should explain the exact remaining step rather than imply it has configured the machine.

A creator-facing deployment should expose plain-language operational states: not configured, validating, downloading, verifying, preparing, starting, ready, degraded, draining, failed, restoring, and stopped. Logs and diagnostics should be useful without requiring the creator to become a systems administrator. Security-sensitive actions require explicit scoped authorization; automation must not silently expose a private machine to the public internet.

### 12.5 Distributed execution and deterministic shadowing

The long-term fleet model includes independently executing shadow instances and partitioned Experience authority. A shadow receives the same canonical ordered inputs and simulation schedule as its active counterpart, independently calculates state and outputs, and suppresses external transmission. It is useful for hot failover and for measuring determinism. It must not copy the primary's calculated state and call that a determinism test.

Determinism evidence must be layered: input sequence/digest, tick and scheduler identity, logical event trace, aggregate revisions, canonical state digest, and output digest. Bit-identical floating-point or physics results across heterogeneous hardware are not assumed; the supported equivalence level must be declared and measured. Divergence records should identify the first reproducible boundary.

For scale-out, a world is decomposed into explicitly owned partitions. Each partition has one fenced write authority at a time; observer delivery, rendering, and simulation compute may scale independently. Partition boundaries require explicit cross-boundary event ordering, entity handoff, ownership transfer, backpressure, and recovery semantics. A partition's shadow is a separate execution role from read-only observer-serving replicas. Splitting observers across gateways does not imply duplicating simulation authority.

### 12.6 Product and evidence boundary

The creator-owned hosting path, federated discovery, turnkey installation, deterministic shadow execution, and multi-host partition scheduler are product goals until their individual acceptance evidence exists. The current local file-backed aggregate store remains a single-host persistence adapter; it is not a distributed consensus or replication system. Static GitHub Pages are documentation/demo artifacts, not live ServerApp telemetry or an Experience hosting endpoint.

The first credible creator pilot must prove a complete local deployment on a clean machine: install/launch, verify a pinned Experience bundle, start it, access it from a second device, persist state across restart, back up and restore it, update/rollback it, and remove it cleanly. Public network exposure should be an explicit later step with authentication, TLS, rate limits, abuse controls, and documented operator responsibility.
