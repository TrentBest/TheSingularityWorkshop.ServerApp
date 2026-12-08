# ServerApp Domain Charter

**Status:** Current domain boundary; implementation maturity is tracked separately below  
**Owner:** ServerApp  
**Last evidence review:** 2026-12-08  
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

Branch comparisons in this matrix retain development revision `e6941c174148bc0493c9a2cc8ad77eb2e37a742b` as the historical donor-comparison snapshot. The latest completed exact-head build/contract evidence is ServerApp CI [#985](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47966376990), which passed on development revision `64140d07b38e8313db5312191bacb59e3473845d`. This run validates the current source plus the City-validated aggregate-store design and charter documentation; the host-queryable role health, correlated observations, cooperative health deadlines, bounded hosted-work admission, host-queryable admission snapshots, admission closure, in-flight drain, and retry-after-timeout implementation remain backed by exact-head CI #977 at source revision `2342212c75b55c023c9433192fc28e4348ab78c0`. Earlier timeout-specific health contract #933 also passed. The expanded Core, Economy, DataWarehouse, file-store, and Execution host contract checks passed in #876; lifecycle-specific role-identity and cross-role operation checks passed in #868. The Operations Control Room static artifact validation [#29](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929846) passed build/upload for site revision `2342212c75b55c023c9433192fc28e4348ab78c0`; it names the host-queryable admission snapshot fields and the deploy job was skipped. The documentation checkpoint at the earlier baseline was revalidated by exact-head ServerApp CI #898; the current health and bounded-work implementation is verified by exact-head CI #942. The preceding StoryBuilder roster revision `f4eddc1b7bfecb98890cc1154febb245d344a044` passed Pages artifact validation [#480](https://github.com/TrentBest/StoryBuilder/actions/runs/47943542764) and .NET CI [#1745](https://github.com/TrentBest/StoryBuilder/actions/runs/47943542848); the Pages deploy job was skipped. The latest roster update `d2eef36d5d4c8beae40dccf3b84cf82912b29f58` passed Pages artifact validation [#481](https://github.com/TrentBest/StoryBuilder/actions/runs/47944241995), with deployment skipped. .NET CI [#1746](https://github.com/TrentBest/StoryBuilder/actions/runs/47944241648) passed and Sith Policy #994 failed because the canonical branch pair is not satisfied. ServerApp Operations Control Room artifact #28 remains a static build/upload proof with deployment skipped; browser acceptance and owner-authorized publication remain open. These are deterministic source-build, contract, and static-artifact proofs, not production-host, browser-acceptance, or deployment evidence.

| Capability | Current maturity | Source / contract evidence | Boundary still open |
|---|---|---|---|
| Server-role manifest validation and local provisioning | CI-verified bounded slice | `docs/SERVER_ROLE_MANIFEST.md`, `src/ServerApp.Core`, `tests/ServerApp.ContractChecks` | Trusted remote artifact retrieval, real activation, and externally observable readiness. |
| Dependency planning and host-capacity placement | CI-verified in-memory proof | `ProvisioningPlanBuilder`, `HostPlacementPlanner`, Core contract checks | No hardware reservation, GPU/network/storage-aware placement, or multi-host scheduler. |
| Execution → FSM_COS → role-adapter composition | CI-verified in-process integration | `src/ServerApp.ExecutionHost/ExecutionComposedProvisioningHost.cs`, `docs/EXECUTION_INTEGRATION.md`, Execution host contract checks | Fixture role adapters and in-memory catalog; no production listener, repository-backed artifact service, or distributed host. |
| Bot-build registry persistence | CI-verified file-store contract | `src/ServerApp.FileStore`, `src/ServerApp.DataWarehouse`, file-store and DataWarehouse contract checks | This store is scoped to the bot-build registry; do not generalize it to all ServerApp state or shared/network filesystem guarantees. |
| Domain-neutral aggregate/event persistence | Design exploration validated against City requirements; no general aggregate store implemented | [Domain Aggregate Store Design](DOMAIN_AGGREGATE_STORE_DESIGN.md), tracked by [issue #26](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/26); City source reviewed at `ea93455688ca7ab2ddc3cf65ccafc23824e28fcf` | City confirms the host/domain split and four persistence scopes. The proposal separates a host-facing authenticated command boundary from a low-level opaque durable store and records the missing audit-envelope, idempotency-recovery, snapshot-ownership, cursor-retention, ambiguous-commit, and read-authorization semantics. City Notebook remains browser-local only. No general aggregate store, shared-world persistence, replication, or production storage is implemented. |
| Deterministic simulation message fabric | CI-verified process-local simulation | `src/ServerApp.Core/SimulationMessageFabric.cs`, `docs/SIMULATION_MESSAGE_FABRIC.md`, Core checks | Volatile, sequential, single-process; no durable broker, retry, quorum, or cross-process delivery. |
| Hosted economy and virtual survey-swarm demonstrations | CI-verified bounded simulations | `src/ServerApp.Economy`, `docs/HOSTED_MARKET_ECONOMY_SIMULATION.md`, `docs/AUTONOMOUS_SWARM_SIMULATION.md` | Not a live financial service, physical swarm, or distributed participant fleet. |
| Competitive bot-build admission and game-neutral session contracts | CI-verified bounded contracts | `docs/COMPETITIVE_LADDER_COMPOSITION.md`, Core/DataWarehouse contract checks | No live SC2 process adapter, durable match history, matchmaking, authoritative results, or public ladder service. |
| Graceful composed-role lifecycle and in-process hosted-component adapter | CI-verified bounded lifecycle, health, hosted-work admission, and host-queryable admission snapshots at `2342212c75b55c023c9433192fc28e4348ab78c0` (exact-head CI #977) | `src/ServerApp.ExecutionHost/ServerRoleLifecycle.cs`, `ServerRoleHostedComponents.cs`, `ServerRoleHostedWorkAdmission.cs`, `ExecutionComposedProvisioningHost.cs`, Execution host contract checks; selectively ported from [PR #23](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/23) | Optional `IServerRoleHostedWorkComponent` implementations close admission and wait for bounded in-flight leases before component drain. Capacity and post-drain attempts are rejected; timeout keeps admission closed and is retryable after work completes. Health observations default to five seconds and timeout to `Unhealthy`. These are cooperative in-process contracts, not OS process supervision: an uncooperative component can still block. No durable restart/reconciliation or production role component is established. PR #23 remains a donor/history branch, not a wholesale merge candidate. |
| ADP approval, OIDC host primitives, and evidence ingress | Candidate-only implementation on PR #24 | [PR #24](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/24), branch `feature/adp-approval-queue-host` (220 ahead / 46 behind at the `e6941c17` comparison snapshot) | Not on development; no live signed-token exchange, production listener, live provider receipt, or complete end-to-end ADP lifecycle proof. |
| Operations Control Room Pages | Source-implemented on development; static artifact validation #26 passed | `site/operations/index.html`, Fleet Lab and Competitive Ladder cross-links, `.github/workflows/pages.yml`; selectively ported from [PR #28](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/28) | Includes a silent five-beat opening sequence with Skip/Replay, reduced-motion summary, keyboard focus handling, and a clearly labelled illustrative boundary. Not deployed or live telemetry. PR #28 remains a historical donor, not a wholesale merge candidate. The workflow builds PRs but deploys only after explicit manual dispatch with `deploy: true` on development. Browser-rendered wide/short, zoom, and mobile checks remain open. |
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

As checked on 2026-12-07, the repository has seven branches: `development`, `master`, `feature/adp-approval-queue-host`, `feature/adp-oidc-host-auth`, `feature/serverapp-operations-control-room-pages`, `fix/prevent-duplicate-active-role-instances`, and `work/candidate-scoped-composition-sessions`. The required permanent pair is exactly `development` + `master`; Sith Policy fails until the five extra refs are reconciled. Preserve them for selective review; branch deletion remains owner-controlled.

No merge, release, package publication, production deployment, public listener exposure, secret/credential configuration, force-push, or branch deletion is authorized by this documentation work.

## 8. Pages runtime and manifest boundary

GitHub Pages is a static artifact host. The current ServerApp Pages workflow builds and uploads `site/`; it does not launch `ServerApp.Cli`, `ServerApp.ExecutionHost`, a web server, or an authenticated ServerApp listener. The current CLI is a one-shot manifest-driven diagnostic provisioner, while `ServerApp.ExecutionHost` is a library integration rather than a web-host executable. Therefore the public Pages route has not been using ServerApp as a running backend.

The Operations Control Room now has a declarative experience manifest at `site/operations/experience.manifest.json`. It owns the five-beat opening, topology labels, status/evidence cards, work lifecycle, authority panel, and navigation. The HTML/CSS/JavaScript owns presentation and interaction, while the manifest owns visitor-facing content and evidence references. The Pages workflow validates required collections and stamps `site/build.json` with source revision and workflow run. The page remains a static manifest-driven client, not a live ServerApp API.

A future hosted topology should keep the Pages client static and place ServerApp on a separately provisioned host (for example, a second desktop used as an isolated acceptance host), exposing only explicitly designed authenticated APIs. The client may then consume a versioned runtime manifest/API, with CORS, identity, authorization, TLS, health, shutdown, and deployment ownership defined before connecting. A local static HTTP server can test the current Pages artifact but does not test ServerApp hosting. Do not configure a public listener or expose a desktop to the internet as part of this work.

## 9. Next proof sequence

1. Validate the expanded all-panel manifest in Pages CI and add browser-level contract checks for loaded/fallback behavior, keyboard access, responsive layout, and evidence freshness; then coordinate a versioned shared contract with StoryBuilder before propagating it to other repositories.
2. Implement the first meaningful host-registered role component on the bounded-work gate; connect real domain work, explicit resource ownership, diagnostic capture, observable failure, health/readiness, and stop/retry cleanup. The reusable admission, in-flight drain, and timeout/retry mechanics are already CI-verified.
3. Reconcile the ADP host from PR #24 against current CiAi/Execution contracts, including the missing positive end-to-end notice → provider observation → immutable packet → accepted evidence → durable lifecycle path.
4. Compare the candidate-scoped composition donor PR #3 with current FSM_COS and MicroBundleDomain contracts; preserve its useful isolation/hash/closure properties without wholesale merging retired host APIs.
5. Complete review of the City-validated aggregate/event persistence design in [DOMAIN_AGGREGATE_STORE_DESIGN.md](DOMAIN_AGGREGATE_STORE_DESIGN.md); settle the host-command/store split, immutable audit envelope, idempotency recovery, snapshot ownership, cursor retention, and authorization on reads before implementing any generic contract.
6. Design durable operational observations and bounded routing separately from the volatile simulation fabric.
7. Complete StoryBuilder's owner-reviewed ServerApp experience brief and browser-level Pages review before considering the Operations Control Room ready for publication.

---

**Domain promise:** ServerApp is the host-owned operations, persistence, and governance layer that turns approved server-role intent into observable, controlled capabilities—without taking ownership of the composition kernel, workflow engine, or hosted domain semantics.
