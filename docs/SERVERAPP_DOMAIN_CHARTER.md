# ServerApp Domain Charter

**Evidence refresh — 2026-12-12:** hosted-component natural-completion observation revision [`752b6ef63a36c98e5f0d9cc3aa51c6d128d44e75`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/752b6ef63a36c98e5f0d9cc3aa51c6d128d44e75) passed exact-head ServerApp CI [#48953871133](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48953871133). Components may expose a natural completion task; the host reports Running, unexpected exit/fault/cancellation, or Stopped with exception type/HRESULT only. This is queryable in-process observation, not proactive monitoring, OS process supervision, or active-role restart recovery. Operations Control Room Pages revision [`f44bdc172ab54c98e2da520e345b5aa51f7f6d82`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/f44bdc172ab54c98e2da520e345b5aa51f7f6d82) passed exact-head CI [#48954161114](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48954161114) and Pages artifact/browser acceptance [#48954161386](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48954161386); deployment was skipped. The final documentation checkpoint [`bbe9304bec547e3724f06d4aecf07a7a6acd9d75`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/bbe9304bec547e3724f06d4aecf07a7a6acd9d75) passed exact-head CI [#48954939076](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48954939076). Seven branches remain; latest Sith Policy [#48954939106](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48954939106) fails closed. No public host or active-role restart recovery is established.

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

The latest documentation/source exact-head ServerApp build and contract evidence is CI [#49032176055](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49032176055), passed for charter revision `7163808a6f43686a1c37b1945949c2643b838166` and experience brief revision `6cacf90678924375720b41025fd6f2649df88f43`. It validates the full solution and Core, Economy, DataWarehouse, file-store, and Execution-host checks. The hosted-component completion contract revision `752b6ef63a36c98e5f0d9cc3aa51c6d128d44e75` separately passed exact-head CI [#48953871133](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48953871133); optional natural-completion tasks expose queryable Running, unexpected exit/fault/cancellation, and Stopped snapshots with exception type/HRESULT only. Completion observation does not rewrite readiness or workflow outcome and is not proactive monitoring or OS process supervision. The first host-registered `serverapp.bot-build-registry` role remains a bounded in-process component whose durable registry data can be reconstructed after component restart; this does not recover an active role after host-process restart. Sith Policy [#889](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48473145309) failed because the repository does not satisfy the canonical `development` + `master` pair; the seven-branch inventory remains owner-controlled. Operations Control Room Pages artifact [#46](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48472942184) passed manifest validation, Jazz Hands stamping, and upload for page revision `852909b0e68e78756b621bc4ba2267c18cdb4b6b`; deployment was skipped. These are source-build, contract, and static-artifact proofs—not production-host, browser-acceptance, live-telemetry, or deployment evidence.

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
| Graceful composed-role lifecycle and in-process hosted-component adapter | Exact-head CI #49032176055 passed | `src/ServerApp.ExecutionHost/ServerRoleLifecycle.cs`, `ServerRoleHostedComponents.cs`, `ServerRoleHostedWorkAdmission.cs`, `ServerRoleDiagnostic.cs`, `ExecutionComposedProvisioningHost.cs`, and the Execution-host contract checks | The host emits correlated drain/stop outcomes and bounded failure descriptions with stage, failure code, exception type, and HRESULT; arbitrary exception messages and stack traces are excluded from routine diagnostics. Component `IAsyncDisposable` cleanup is explicit and a failed disposal is retryable without repeating confirmed component stop. Drain/stop remain cooperative in-process contracts; proactive component-exit notification/monitoring, resource-specific cleanup proofs, OS process supervision, and active-role restart/reconciliation remain open. PR #23 remains a donor/history branch, not a wholesale merge candidate. |
| ADP approval, OIDC host primitives, and evidence ingress | Candidate-only implementation on PR #24 | [PR #24](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/24), branch `feature/adp-approval-queue-host` (220 ahead / 46 behind at the `e6941c17` comparison snapshot) | Not on development; no live signed-token exchange, production listener, live provider receipt, or complete end-to-end ADP lifecycle proof. |
| Operations Control Room Pages | Manifest-driven source-implemented client; Pages artifact/browser acceptance #49032355078 passed | `site/operations/experience.manifest.json`, `site/operations/index.html`, Fleet Lab and Competitive Ladder cross-links; selectively ported from [PR #28](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/28) | The versioned manifest owns the five-beat opening, topology, status/evidence cards, bounded-work lifecycle, authority panel, and navigation. The page loads the generated `site/build.json` after manifest rendering and links the exact Pages run/source SHA. Pages artifact #49032355078 passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and upload; deployment was skipped. The latest manifest pins the current documentation checkpoint and exact-head CI. This is a static client, not live telemetry. PR #28 remains a historical donor, not a wholesale merge candidate. Browser-rendered wide/short, zoom, and mobile checks remain open. |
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

As checked on 2026-12-10, the repository has seven branches: `development`, `master`, `feature/adp-approval-queue-host`, `feature/adp-oidc-host-auth`, `feature/serverapp-operations-control-room-pages`, `fix/prevent-duplicate-active-role-instances`, and `work/candidate-scoped-composition-sessions`. The required permanent pair is exactly `development` + `master`; Sith Policy fails until the five extra refs are reconciled. Preserve them for selective review; branch deletion remains owner-controlled.

No merge, release, package publication, production deployment, public listener exposure, secret/credential configuration, force-push, or branch deletion is authorized by this documentation work.

## 8. Pages runtime and manifest boundary

GitHub Pages is a static artifact host. The current ServerApp Pages workflow builds and uploads `site/`; it does not launch `ServerApp.Cli`, `ServerApp.ExecutionHost`, a web server, or an authenticated ServerApp listener. The current CLI is a one-shot manifest-driven diagnostic provisioner, while `ServerApp.ExecutionHost` is a library integration rather than a web-host executable. Therefore the public Pages route has not been using ServerApp as a running backend.

The Operations Control Room now has a declarative experience manifest at `site/operations/experience.manifest.json`. It owns the five-beat opening, topology labels, status/evidence cards, work lifecycle, authority panel, and navigation. The HTML/CSS/JavaScript owns presentation and interaction, while the manifest owns visitor-facing content and evidence references. The Pages workflow validates required collections and stamps `site/build.json` with source revision and workflow run. After manifest rendering, the page loads that generated provenance and links the exact Pages run and source commit; validation matches the workflow's string-form run ID. The page remains a static manifest-driven client, not a live ServerApp API.

A future hosted topology should keep the Pages client static and place ServerApp on a separately provisioned host (for example, a second desktop used as an isolated acceptance host), exposing only explicitly designed authenticated APIs. The client may then consume a versioned runtime manifest/API, with CORS, identity, authorization, TLS, health, shutdown, and deployment ownership defined before connecting. A local static HTTP server can test the current Pages artifact but does not test ServerApp hosting. Do not configure a public listener or expose a desktop to the internet as part of this work.

## 9. Next proof sequence

1. Validate the expanded all-panel manifest in Pages CI and add browser-level contract checks for loaded/fallback behavior, keyboard access, responsive layout, and evidence freshness; then coordinate a versioned shared contract with StoryBuilder before propagating it to other repositories.
2. Extend issue #7 with proactive component-exit notification/monitoring, resource-specific cleanup/failure-injection proofs, and an explicit active-role restart/reconciliation policy. Bounded diagnostics, correlated drain/stop outcomes, and retry-safe component disposal are now CI-verified; keep durable registry data recovery distinct from active-role lifecycle recovery.
3. Reconcile the ADP host from PR #24 against current CiAi/Execution contracts, including the missing positive end-to-end notice → provider observation → immutable packet → accepted evidence → durable lifecycle path.
4. Compare the candidate-scoped composition donor PR #3 with current FSM_COS and MicroBundleDomain contracts; preserve its useful isolation/hash/closure properties without wholesale merging retired host APIs.
5. Complete review of the City-validated aggregate/event persistence design in [DOMAIN_AGGREGATE_STORE_DESIGN.md](DOMAIN_AGGREGATE_STORE_DESIGN.md); settle the host-command/store split, immutable audit envelope, idempotency recovery, snapshot ownership, cursor retention, and authorization on reads before implementing any generic contract.
6. Design durable operational observations and bounded routing separately from the volatile simulation fabric.
7. Complete StoryBuilder's owner-reviewed ServerApp experience brief and browser-level Pages review before considering the Operations Control Room ready for publication.

---

**Domain promise:** ServerApp is the host-owned operations, persistence, and governance layer that turns approved server-role intent into observable, controlled capabilities—without taking ownership of the composition kernel, workflow engine, or hosted domain semantics.
