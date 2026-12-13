**Evidence refresh — 2026-12-12:** current source checkpoint [`1d28825e`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/1d28825e0133840f2affb3b7d0c54bd1932d5fcf) passed exact-head ServerApp CI [#1156](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49079691438), including full solution builds and Core, Economy, DataWarehouse, FileStore durability, and Execution-host contract checks. Operations Control Room Pages artifact [#69](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49079691544) passed additive manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload; deployment was skipped. The dedicated validator checks repository identity, static-only capability declarations, evidence commit/HTTPS provenance, local navigation destinations, and minimum collection sizes without blocking additive cards. StoryBuilder roster [`efe319d0`](https://github.com/TrentBest/StoryBuilder/commit/efe319d03fb9caf3ab01c0f60b4dfafa482b37ed) records the current ServerApp evidence and limits. Sith Policy [#978](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49079691439) remains fail-closed because seven refs exist. No public listener, authenticated remote operations, live fleet telemetry, operational ADP handoff, active-role restart recovery, or production deployment is established.

**Evidence refresh — 2026-12-13:** current development checkpoint [`f2327f8e`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/f2327f8e9555064ab58825b1ea3183c43deebfdf) passed exact-head ServerApp CI [#49080129346](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080129346), including solution builds and Core, Economy, DataWarehouse, FileStore durability, and Execution-host contract checks. Operations Control Room Pages [#49080129762](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080129762) passed additive manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload; deployment was skipped. The visitor experience validates seven status cards and nine evidence gates. Sith Policy [#49080129440](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080129440) remains fail-closed because seven refs exist. The opt-in execution-observation journal is CI-verified; no live authenticated ADP handoff, production listener, or active-role restart recovery is established.

**Status:** Current domain boundary; implementation maturity is tracked separately below  
**Owner:** ServerApp  
**Last evidence review:** 2026-12-12  
**Authoritative work branch:** `development`

## 1. Domain statement

**ServerApp owns the host-side operations, persistence, and governance of approved server roles and remote-compute sessions.**

It is the boundary that turns host-approved intent into an operated capability: validate bounded requests and manifests; resolve approved role definitions and dependencies; plan against declared or measured capacity; coordinate trusted composition and workflow execution through their owning systems; activate registered role adapters; establish readiness; maintain operational identity and state; route only authorized traffic; observe, drain, stop, and recover hosted work.

The long-range fleet vision includes landing-experience hosts, platform services, persistent Experience compute, client I/O gateways, rendering roles, and specialized Workshop services. This is a product direction, not a claim that those production services exist today.

## 2. What ServerApp owns

| Responsibility | ServerApp's boundary |
|---|---|
| Host composition | Select and register host-approved services, adapters, policies, storage, and dependencies. |
| Provisioning | Validate role requests, resolve host-owned role definitions, check dependencies, and coordinate provisioning. |
| Capacity operations | Plan placement against declared capacity and measured constraints; distinguish a plan from a real reservation. |
| Role operations | Own the host-facing activation, readiness, observation, drain, stop, retry, and recovery contract. |
| Persistence | Select and operate host-owned stores for ServerApp-owned durable records; define commit, recovery, retention, and failure behavior. |
| Governance | Enforce host policy, identity binding, authorization, approval, provenance, and bounded capabilities before privileged work. |
| Operational routing | Route only authenticated and authorized messages to the correct role/session; preserve correlation and bounded delivery semantics. |
| Evidence and status | Expose truthful, revision-correlated operational observations without presenting simulations or static pages as live telemetry. |
| Role health | Query current health through a host-registered adapter and preserve the distinction between readiness, health, workflow outcome, and lifecycle state. |
| Bounded-work operations | Query point-in-time admission state and accepted/rejected/in-flight counters without mutating the gate; retain admission closure and drain as explicit lifecycle operations. |

## 3. Explicit ownership handoffs

| System | Owns | ServerApp handoff |
|---|---|---|
| FSM_COS | MicroBundle catalog resolution, dependency composition, arbitration, and RuntimeAssembly creation | ServerApp supplies host-approved composition inputs and owns activation/lifecycle after composition. |
| FSM_Execution | Host-authored workflow definitions, handler execution, run lifecycle, cancellation, and workflow outcomes | ServerApp submits bounded provisioning/operations workflows and owns host adapters and operational consequences. |
| FSM_API | State/context and process-group execution primitives | ServerApp uses these primitives through owning systems; it does not invent a competing clock or lifecycle kernel. |
| DataWarehouse | High-performance in-memory data structures and catalogue operations | ServerApp may use it as a hot operational index; handles and native addresses are not durable identity. |
| ServerApp.FileStore | Concrete database-free file-store adapter for the bot-build registry | ServerApp host configuration supplies the store and owns its path, lifecycle, and recovery policy. |
| Economy | Economic meaning, ledger invariants, and transaction semantics | ServerApp hosts deterministic participants and coordinates bounded simulation messages; it does not settle real financial transactions. |
| CiAi / ADP | CI evidence production, repository development pipeline, and typed proposals | ServerApp is the intended host-side policy/approval/evidence boundary; candidate ADP integration remains isolated until reconciled and proven. |
| FSM_REST | Optional reusable ASP.NET Core hosting adapter, if selected and verified | ServerApp owns listener configuration, TLS, endpoint exposure, authentication/authorization policy, credentials, and operational controls. |
| AnyApp / WebApp | Desktop and browser application hosts/presentation | They consume server capabilities; neither is presumed to proxy through the other. |
| Experiences / Domains | Experience semantics, world state, external domain identity/facade, and domain policy | ServerApp hosts approved roles and routes bounded traffic; it does not own the content or domain semantics. |
| Renderer / Visualize / GUI | Rendering, visualization, and semantic presentation | ServerApp supplies truthful operational data/contracts; it does not claim an integration from a visual resemblance. |
| StoryBuilder | Shared Workshop narrative and Pages coordination | ServerApp owns its technical truth and its own Pages implementation; StoryBuilder coordinates the visitor grammar. |

A dependency, link, shared visual style, or passing build in a neighboring repository is not proof of runtime integration. Record exact source pins and contract tests where an integration is claimed.

## 4. Maturity vocabulary

Use these terms at the point of each claim:

- **Conceptual:** product direction or an unimplemented capability.
- **Contract-defined:** an explicit schema, interface, policy, or acceptance contract exists.
- **Source-implemented:** implementation exists in the identified source tree.
- **Locally tested:** the named checks passed locally at the identified revision.
- **CI-verified:** the named workflow and checks passed for the exact source revision.
- **Operationally exercised:** the capability was exercised in its intended host/runtime environment with recorded evidence.
- **Production-ready:** operational, security, recovery, capacity, and deployment requirements have been reviewed and accepted. Do not infer this from CI.

## 5. Current capability and evidence matrix

Latest exact-head ServerApp CI [#1164](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080976292) passed on development revision `73ff954216b122f41b30ec03fe96e4300d49d526`, validating the full solution plus Core, Economy, DataWarehouse, file-store, and Execution-host contract suites. Operations Control Room Pages artifact [#73](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080972373) passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload; deployment was skipped. The current visitor surface has a seven-node topology, seven status cards, four workflow steps, and nine evidence gates. Browser acceptance covers source/provenance links, Skip/Replay, short desktop/mobile overflow, reduced-motion summary, keyboard focus containment/restoration, and no uncaught browser errors. Wide/short zoom, touch-specific review, and owner visual acceptance remain open. Sith Policy [#985](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080972116) fails closed because seven refs remain instead of exactly `development` and `master`; preserve extra refs for owner-led reconciliation. StoryBuilder roster handoff [commit `09402fda`](https://github.com/TrentBest/StoryBuilder/commit/09402fdaac2d69192780b204a2b442b70efe794e) has Pages artifact [#938](https://github.com/TrentBest/StoryBuilder/actions/runs/49081041006) uploaded and CiAi validation passed; StoryBuilder .NET/browser workflow [#2203](https://github.com/TrentBest/StoryBuilder/actions/runs/49081040999) completed successfully, including browser persistence checks. StoryBuilder Pages artifact [#938](https://github.com/TrentBest/StoryBuilder/actions/runs/49081041006) passed its build and CiAi validation; deployment was skipped.

| Capability | Current maturity | Source / contract evidence | Boundary still open |
|---|---|---|---|
| Server-role manifest validation and local provisioning | CI-verified bounded slice | `docs/SERVER_ROLE_MANIFEST.md`, `src/ServerApp.Core`, `tests/ServerApp.ContractChecks` | Trusted remote artifact retrieval, real activation, and externally observable readiness. |
| Dependency planning and host-capacity placement | CI-verified in-memory proof | `ProvisioningPlanBuilder`, `HostPlacementPlanner`, Core contract checks | No hardware reservation, GPU/network/storage-aware placement, or multi-host scheduler. |
| Execution → FSM_COS → role-adapter composition | CI-verified in-process integration | `src/ServerApp.ExecutionHost/ExecutionComposedProvisioningHost.cs`, `docs/EXECUTION_INTEGRATION.md`, Execution host contract checks | The first concrete host-registered in-process role (`serverapp.bot-build-registry`) is CI-verified in the optional DataWarehouse integration at exact-head CI #1024; no production listener, repository-backed artifact delivery service, or distributed host. |
| Bot-build registry persistence and hosted role | CI-verified durable file-store contract plus bounded in-process role integration | `src/ServerApp.FileStore`, `src/ServerApp.DataWarehouse/BotBuildRegistryRoleComponent.cs`, `src/ServerApp.DataWarehouse/DurableBotBuildRegistry.cs`, DataWarehouse and file-store contract checks; exact-head CI #1024 | The host supplies directory and capacity policy; the host-owned factory rejects unapproved role IDs. Exact-build lookup, registration, and eligibility changes use bounded work leases. The hot catalogue is reconstructed from the authoritative file store on component startup; a new component instance recovers registry data. Health observes hot-catalogue availability, not backing-store health. This remains scoped to the bot-build registry and does not persist active-role lifecycle or imply shared/network filesystem guarantees. |
| Domain-neutral aggregate/event persistence | Design exploration validated against City requirements; no general aggregate store implemented | [Domain Aggregate Store Design](DOMAIN_AGGREGATE_STORE_DESIGN.md), tracked by [issue #26](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/26); City source reviewed at `ea93455688ca7ab2ddc3cf65ccafc23824e28fcf` | City confirms the host/domain split and four persistence scopes. The proposal separates a host-facing authenticated command boundary from a low-level opaque durable store and records the missing audit-envelope, idempotency-recovery, snapshot-ownership, cursor-retention, ambiguous-commit, and read-authorization semantics. City Notebook remains browser-local only. No general aggregate store, shared-world persistence, replication, or production storage is implemented. |
| Deterministic simulation message fabric | CI-verified process-local simulation | `src/ServerApp.Core/SimulationMessageFabric.cs`, `docs/SIMULATION_MESSAGE_FABRIC.md`, Core checks | Volatile, sequential, single-process; no durable broker, retry, quorum, or cross-process delivery. |
| Hosted economy and virtual survey-swarm demonstrations | CI-verified bounded simulations | `src/ServerApp.Economy`, `docs/HOSTED_MARKET_ECONOMY_SIMULATION.md`, `docs/AUTONOMOUS_SWARM_SIMULATION.md` | Not a live financial service, physical swarm, or distributed participant fleet. |
| Competitive bot-build admission and game-neutral session contracts | CI-verified bounded contracts | `docs/COMPETITIVE_LADDER_COMPOSITION.md`, Core/DataWarehouse contract checks | No live SC2 process adapter, durable match history, matchmaking, authoritative results, or public ladder service. |
| Graceful composed-role lifecycle and in-process hosted-component adapter | Exact-head CI #49034085841 passed | `src/ServerApp.ExecutionHost/ServerRoleLifecycle.cs`, `ServerRoleHostedComponents.cs`, `ServerRoleHostedWorkAdmission.cs`, `ServerRoleDiagnostic.cs`, `ExecutionComposedProvisioningHost.cs`, and the Execution-host contract checks | The host emits correlated drain/stop outcomes and bounded failure descriptions with stage, failure code, exception type, and HRESULT; arbitrary exception messages and stack traces are excluded from routine diagnostics. Component `IAsyncDisposable` cleanup is explicit and a failed disposal is retryable without repeating confirmed component stop. Drain/stop remain cooperative in-process contracts; proactive component-exit notification/monitoring, resource-specific cleanup proofs, OS process supervision, and active-role restart/reconciliation remain open. PR #23 remains a donor/history branch, not a wholesale merge candidate. |
| ADP approval, OIDC host primitives, and evidence ingress | Candidate-only donor; not implemented on current development | [PR #24](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/24), `feature/adp-approval-queue-host` (220 ahead / 358 behind; merge base `a0ea4441975c19182f19979b27fdeb86932c8ee4`); OIDC donor `feature/adp-oidc-host-auth` (104 ahead / 358 behind) | Donor pins FSM_Execution `6deb8da6a5aadd20ef9cb53f68ddf3533ac24484` and references `Execution.Approvals.AspNetCore`, absent from current ServerApp pin `9907f158b6fa38ab7556bbbc373a0b4097ae53c2`. Selective API reconciliation and exact-head tests are required; no live signed-token exchange, listener, provider receipt, or complete ADP lifecycle proof. |
| Operations Control Room Pages | Manifest-driven source-implemented client; Pages artifact/browser acceptance #49034086112 passed | `site/operations/experience.manifest.json`, `site/operations/index.html`, Fleet Lab and Competitive Ladder cross-links; selectively ported from [PR #28](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/28) | The versioned manifest owns the five-beat opening, topology, status/evidence cards, bounded-work lifecycle, authority panel, and navigation. The page loads the generated `site/build.json` after manifest rendering and links the exact Pages run/source SHA. Pages artifact #49034086112 passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and upload; deployment was skipped. The latest manifest pins the current documentation checkpoint and exact-head CI. This is a static client, not live telemetry. PR #28 remains a historical donor, not a wholesale merge candidate. Browser-rendered wide/short, zoom, and mobile checks remain open. |
| Production listener, production identity, remote process supervision, distributed scheduling/routing, multi-host recovery, and live fleet | Conceptual / planned | Architecture and open issues define direction | Requires selected provider/security decisions, contracts, operational tests, and explicit owner authorization for public exposure/deployment. |

## 6. Operational invariants

- A manifest is bounded declarative intent, never an unrestricted shell/script or arbitrary code-loading request.
- Client/request data cannot select arbitrary bundle IDs, handler keys, type names, executable paths, or privileged operations.
- Composition success is not role readiness. Workflow success is not proof of a listening service.
- A placement plan is not a capacity reservation. A process being alive is not proof of health or correct routing.
- A message being accepted is not proof of delivery; a notice receipt is not proof that its evidence packet is trusted.
- Durable state must have explicit identity, schema, commit, replay, corruption, and recovery rules. Do not persist process-local handles as durable identity.
- Identity, authentication, authorization, approval, and execution are distinct gates.
- Static Pages, illustrative maps, and deterministic simulations must be visibly distinguished from live host telemetry.
- Fail closed when provenance, identity, resource bounds, required evidence, or authority is missing.
- Keep human authority over merge, release, package publication, production deployment, privileged dispatch, and branch deletion.

## 7. Current repository governance snapshot

As checked on 2026-12-13, the repository has seven refs: `development`, `master`, `feature/adp-approval-queue-host`, `feature/adp-oidc-host-auth`, `feature/serverapp-operations-control-room-pages`, `fix/prevent-duplicate-active-role-instances`, and `work/candidate-scoped-composition-sessions`. Sith Policy [#961](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49034085889) fails because the required permanent pair is exactly `development` + `master`; the five extra refs remain owner-controlled. PR #24 is now 220 ahead / 358 behind current development, and the OIDC donor is 104 ahead / 358 behind. Preserve all donors for selective review; branch deletion remains owner-controlled.

No merge, release, package publication, production deployment, public listener exposure, secret/credential configuration, force-push, or branch deletion is authorized by this documentation work.

## 8. Pages runtime and manifest boundary

GitHub Pages is a static artifact host. The current ServerApp Pages workflow builds and uploads `site/`; it does not launch `ServerApp.Cli`, `ServerApp.ExecutionHost`, a web server, or an authenticated ServerApp listener. The current CLI is a one-shot manifest-driven diagnostic provisioner, while `ServerApp.ExecutionHost` is a library integration rather than a web-host executable. Therefore the public Pages route has not been using ServerApp as a running backend.

The Operations Control Room now has a declarative experience manifest at `site/operations/experience.manifest.json`. It owns the five-beat opening, topology labels, status/evidence cards, work lifecycle, authority panel, and navigation. The HTML/CSS/JavaScript owns presentation and interaction, while the manifest owns visitor-facing content and evidence references. The Pages workflow validates required collections and stamps `site/build.json` with source revision and workflow run. After manifest rendering, the page loads that generated provenance and links the exact Pages run and source commit; validation matches the workflow's string-form run ID. The page remains a static manifest-driven client, not a live ServerApp API.

A future hosted topology should keep the Pages client static and place ServerApp on a separately provisioned host (for example, a second desktop used as an isolated acceptance host), exposing only explicitly designed authenticated APIs. The client may then consume a versioned runtime manifest/API, with CORS, identity, authorization, TLS, health, shutdown, and deployment ownership defined before connecting. A local static HTTP server can test the current Pages artifact but does not test ServerApp hosting. Do not configure a public listener or expose a desktop to the internet as part of this work.

## 9. Durable execution evidence

The Execution host emits run-correlated observations through an optional observer seam. `ServerApp.FileStore.FileServerRoleExecutionObserver` provides a bounded, non-blocking JSONL journal adapter. Each accepted record is flushed to disk by a single writer; `DisposeAsync` completes the queue drain; queue overflow is observable through `DroppedObservationCount`; and startup repairs an incomplete final line. This adapter must be explicitly supplied at the host composition root. It does not make the observer a transactional audit participant, does not persist active runtime objects, and does not restore running roles after process restart. The full file-store durability and Execution-host contract suites passed exact-head CI [#1164](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49080976292) on development revision `73ff954216b122f41b30ec03fe96e4300d49d526`.

## 10. Next proof sequence

1. Reconcile the ADP host from [PR #24](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/24) against the current CiAi, FSM_Execution, and Profiles contracts. The donor is 220 commits ahead / 333 behind; its old Execution pin references an approval project absent from the current pin. Port only compatible task/evidence/identity components, adapt approval hosting to current APIs, and add a positive authenticated notice → provider observation → immutable packet → accepted evidence → durable task transition → human approval contract. Do not merge the donor wholesale.
2. Continue the versioned StoryBuilder/CiAi Pages manifest contract, including canonical routes, source/evidence provenance, and explicit static-versus-live declarations. Keep repository-owned technical truth authoritative.
3. Extend issue #7 with a host-owned notification policy and resource-specific failure-injection proofs; preserve the distinction between queryable completion and proactive monitoring.
4. Define active-role restart/reconciliation separately from bot-build registry-data recovery.
5. Compare candidate-scoped composition donor PR #3 with current FSM_COS and MicroBundleDomain contracts; preserve useful isolation/hash/closure properties without wholesale merging retired host APIs.
6. Complete review of the City-validated aggregate/event persistence design; settle the host-command/store split, immutable audit envelope, idempotency recovery, snapshot ownership, cursor retention, and read authorization before implementing a generic contract.
7. Complete browser zoom and touch review plus owner acceptance for the Operations Control Room before considering public Pages publication.

---

**Domain promise:** ServerApp is the host-owned operations, persistence, and governance layer that turns approved server-role intent into observable, controlled capabilities—without taking ownership of the composition kernel, workflow engine, or hosted domain semantics.
