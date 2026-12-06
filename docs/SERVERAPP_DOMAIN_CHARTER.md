# ServerApp Domain Charter

**Status:** Current domain boundary; implementation maturity is tracked separately below  
**Owner:** ServerApp  
**Last evidence review:** 2026-12-06  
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

Branch comparisons in this matrix use development revision `e6941c174148bc0493c9a2cc8ad77eb2e37a742b` as the comparison snapshot. The latest completed full build/contract evidence is ServerApp CI [#816](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47688417872) on baseline source revision `4d6f6f67cd8fd3945b58858db187d0a7d9f68308`. That run passed pinned source checkouts, Core/CLI, Economy, DataWarehouse, MachineReport, Execution host, Core checks, DataWarehouse checks, file-store durability checks, and Execution host checks. It does not validate later lifecycle, hosted-component, Pages, or documentation commits. Lifecycle candidate CI [#835](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47690760328) remains queued. Development-tip CI [#863](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47693915544) is queued against `884a3211e66e0c6169e372f60ff067df3e1d6d9d`; this charter and the experience-brief evidence update are later documentation-only commits and require their own exact-head validation. Operations Control Room Pages artifact run [#26](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47693585962) remains pending for the page source. Do not project CI #816's result onto those later changes. This is deterministic source-build and contract evidence, not a production-host claim.

| Capability | Current maturity | Source / contract evidence | Boundary still open |
|---|---|---|---|
| Server-role manifest validation and local provisioning | CI-verified bounded slice | `docs/SERVER_ROLE_MANIFEST.md`, `src/ServerApp.Core`, `tests/ServerApp.ContractChecks` | Trusted remote artifact retrieval, real activation, and externally observable readiness. |
| Dependency planning and host-capacity placement | CI-verified in-memory proof | `ProvisioningPlanBuilder`, `HostPlacementPlanner`, Core contract checks | No hardware reservation, GPU/network/storage-aware placement, or multi-host scheduler. |
| Execution → FSM_COS → role-adapter composition | CI-verified in-process integration | `src/ServerApp.ExecutionHost/ExecutionComposedProvisioningHost.cs`, `docs/EXECUTION_INTEGRATION.md`, Execution host contract checks | Fixture role adapters and in-memory catalog; no production listener, repository-backed artifact service, or distributed host. |
| Bot-build registry persistence | CI-verified file-store contract | `src/ServerApp.FileStore`, `src/ServerApp.DataWarehouse`, file-store and DataWarehouse contract checks | This store is scoped to the bot-build registry; do not generalize it to all ServerApp state or shared/network filesystem guarantees. |
| Deterministic simulation message fabric | CI-verified process-local simulation | `src/ServerApp.Core/SimulationMessageFabric.cs`, `docs/SIMULATION_MESSAGE_FABRIC.md`, Core checks | Volatile, sequential, single-process; no durable broker, retry, quorum, or cross-process delivery. |
| Hosted economy and virtual survey-swarm demonstrations | CI-verified bounded simulations | `src/ServerApp.Economy`, `docs/HOSTED_MARKET_ECONOMY_SIMULATION.md`, `docs/AUTONOMOUS_SWARM_SIMULATION.md` | Not a live financial service, physical swarm, or distributed participant fleet. |
| Competitive bot-build admission and game-neutral session contracts | CI-verified bounded contracts | `docs/COMPETITIVE_LADDER_COMPOSITION.md`, Core/DataWarehouse contract checks | No live SC2 process adapter, durable match history, matchmaking, authoritative results, or public ladder service. |
| Graceful composed-role lifecycle and in-process hosted-component adapter | Source-implemented on development; lifecycle candidate CI #835 and development-tip CI #863 pending | `src/ServerApp.ExecutionHost/ServerRoleLifecycle.cs`, `ServerRoleHostedComponents.cs`, `ExecutionComposedProvisioningHost.cs`, Execution host contract checks; selectively ported from [PR #23](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/23) | In-process, host-allowlisted component only; no OS process supervision, durable restart/reconciliation, or production role component. PR #23 remains a donor/history branch, 15 ahead / 46 behind at the `e6941c17` comparison snapshot. |
| ADP approval, OIDC host primitives, and evidence ingress | Candidate-only implementation on PR #24 | [PR #24](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/24), branch `feature/adp-approval-queue-host` (220 ahead / 46 behind at the `e6941c17` comparison snapshot) | Not on development; no live signed-token exchange, production listener, live provider receipt, or complete end-to-end ADP lifecycle proof. |
| Operations Control Room Pages | Source-implemented on development; Pages artifact run #26 pending | `site/operations/index.html`, Fleet Lab and Competitive Ladder cross-links, `.github/workflows/pages.yml`; selectively ported from [PR #28](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/28) | Includes a silent five-beat opening sequence with Skip/Replay, reduced-motion summary, keyboard focus handling, and a clearly labelled illustrative boundary. Not deployed or live telemetry. PR #28 remains a historical donor, 7 ahead / 42 behind at the `e6941c17` comparison snapshot. The workflow builds PRs but deploys only after explicit manual dispatch with `deploy: true` on development. Browser-rendered wide/short, zoom, and mobile checks remain open. |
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

As checked on 2026-12-06, the repository has seven branches: `development`, `master`, `feature/adp-approval-queue-host`, `feature/adp-oidc-host-auth`, `feature/serverapp-operations-control-room-pages`, `fix/prevent-duplicate-active-role-instances`, and `work/candidate-scoped-composition-sessions`. The required permanent pair is exactly `development` + `master`; Sith Policy fails until the five extra refs are reconciled. Preserve them for selective review; branch deletion remains owner-controlled.

No merge, release, package publication, production deployment, public listener exposure, secret/credential configuration, force-push, or branch deletion is authorized by this documentation work.

## 8. Next proof sequence

1. Complete exact-head CI validation of the selectively ported role-lifecycle slice; then supply the first real host-registered role component and prove health, drain, stop, retry, and recovery.
2. Reconcile the ADP host from PR #24 against current CiAi/Execution contracts, including the missing positive end-to-end notice → provider observation → immutable packet → accepted evidence → durable lifecycle path.
3. Compare the candidate-scoped composition donor PR #3 with current FSM_COS and MicroBundleDomain contracts; preserve its useful isolation/hash/closure properties without wholesale merging retired host APIs.
4. Define the first real host-registered role component and prove readiness, health, drain, stop, retry, and recovery without implying distributed operation.
5. Design durable operational observations and bounded routing separately from the volatile simulation fabric.
6. Complete StoryBuilder's owner-reviewed ServerApp experience brief and browser-level Pages review before considering the Operations Control Room ready for publication.

---

**Domain promise:** ServerApp is the host-owned operations, persistence, and governance layer that turns approved server-role intent into observable, controlled capabilities—without taking ownership of the composition kernel, workflow engine, or hosted domain semantics.
