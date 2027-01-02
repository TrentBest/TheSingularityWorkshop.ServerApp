**Current evidence checkpoint (2026-12-28):** exact-head ServerApp CI [#1766](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52236066723) passed on [`bce3a8b6`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/bce3a8b6b7edaaf438f35f0590f7f04112be85ee). The architecture now records the creator-owned hosting and optional federation direction, including MicroBundle artifact verification boundaries, independent creator hosting, shadow execution, and single-writer world partitions. Coordination is tracked in [ServerApp #37](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/37) (creator deployment path) and [#38](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/38) (deterministic shadowing and partition authority), with the CreatorNetwork handoff in [CreatorNetwork #14](https://github.com/TrentBest/TheSingularityWorkshop.CreatorNetwork/issues/14). The current HTTP host remains loopback-only and requires explicit OIDC configuration; the local diagnostic CLI is an in-process readiness proof, not a creator Experience deployment. No public ingress, turnkey installer, multi-host replication, or live Pages backend is claimed. NuGet and `master` remain untouched; Sith Policy remains fail-closed while extra refs exist.

**Current evidence checkpoint (2026-12-23):** ServerApp exact-head CI [#1544](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/51490594796) passed on development commit [`66c0aa10`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/66c0aa1050fda9b75149cdb8117b1ddf2bae3e21). The Operations Control Room is a static GitHub Pages client; Pages #139 passed manifest validation, provenance stamping, route/anchor validation, Chromium browser acceptance, the exact-source CI gate, and deployment of the refreshed 16-card / 25-gate artifact. OpenClaw-related registry and integration work is backburnered at the owner's direction; existing code and test evidence are historical only and are not an active integration target. Sith Policy remains fail-closed while extra refs remain; no branch was deleted or rewritten.

**Current evidence checkpoint (2026-12-20):** exact-head ServerApp CI [#1518](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/50597125990) passed on [`54b98efd`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/54b98efda64140093f7f1f5f6b00a654267ab19a), including the new JSONL CiAi evidence-admission ledger and contract coverage for first admission, exact retry, restart replay, and changed-packet conflict. The ledger binds canonical V1 packet bytes/digest to the exact repository/workflow/run/attempt/provider-head identity, flushes before acknowledgement, and remains a persistence primitive only: the executable host does not yet register the observer/composer/ledger or connect accepted evidence to separate human approval and FSM_Execution transition. Pages [#133](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/50594706241) passed Chromium browser acceptance, the exact-source CI gate, and deployed the static development preview. Artifact `17352909532` is 32,904 bytes (SHA-256 `fabb2a6e86c1b99d480f5723f613aa7c4434b4e512cef42bf8c3a55a4379c9c9`). The Operations Control Room remains a static visitor experience, not a live ServerApp process or telemetry endpoint. Sith Policy still fails closed because seven refs remain; no branch cleanup was performed.

**Lifecycle follow-up (2026-12-15):** host disposal now preserves the optional completion-notification subscription until active-role stop is confirmed. A failed disposal remains retryable; natural completion after the failure is observed exactly once, and successful disposal retry releases the runtime assembly without repeating workflow-coordinator disposal. Exact-head CI [#1413](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49468223555) passed on [`d70a27db`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/d70a27db81c82491ff36bcc4ae328347050df8e6). The 22-gate Operations Control Room passed Pages [#114](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49468531256): manifest validation, provenance/Jazz Hands stamping, Chromium browser acceptance, and static artifact upload. Artifact `16846360909` is 31,660 bytes (SHA-256 `e7d3ad2767a3a9460d8dccc2fedeb53b551670588f78a3308f4913e66cd294ba`); deployment was skipped.

<!-- The Singularity Workshop moniker -->
<p align="center"><a href="https://github.com/TrentBest"><img src="https://raw.githubusercontent.com/TrentBest/TheSingularityWorkshop.Visualize/development/docs/assets/moniker.svg" alt="The Singularity Workshop animated moniker" width="720" /></a></p>

# ✳️ 00 ServerApp

**Current evidence checkpoint (2026-12-15):** hosted-component completion is now proactively observable through an optional in-process notification adapter, correlated to the hosted instance and surfaced as an ordered `role-completion` observation. Unexpected natural completion during a failed or timed-out stop is observed exactly once; the role, runtime assembly, and instance reservation remain retryable/held until a later stop is confirmed. Observer failures are isolated and counted without changing readiness, workflow outcome, or lifecycle. Exact-head ServerApp CI [#1406](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49462491841) passed on [`12f73b10`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/12f73b105346aa8f5975e5cf46ebb8d66b532fd5). The 20-gate Pages #110 and corrected 21-gate Pages #112 are historical accepted artifacts. The current 22-gate manifest adds failed-host-disposal completion coverage and passed Pages [#114](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49468531256), uploading artifact `16846360909` (31,660 bytes, SHA-256 `e7d3ad2767a3a9460d8dccc2fedeb53b551670588f78a3308f4913e66cd294ba`); deployment was skipped. The Operations Control Room remains static and is not live fleet telemetry. Sith Policy [#1230](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49462491848) remains non-compliant because five extra refs remain beyond `development` + `master`; no branch cleanup was performed. No release or public deployment is claimed.

[![Sith Policy](assets/sith-policy.svg)](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/workflows/sith-policy.yml)
**ServerApp is the Workshop's host platform for the operations, persistence, and governance of approved server roles and remote-compute sessions.** Its intended boundary validates bounded role intent, plans dependencies and capacity, coordinates composition and workflow execution through FSM_COS and FSM_Execution, and owns host-side policy, persistence, and operational control.

The current development source contains bounded slices: local manifest provisioning and in-memory placement; Execution → FSM_COS → role-adapter composition; host-owned graceful drain/stop; host-allowlisted in-process components; and bounded work admission with tracked leases. The first concrete host-registered domain role is `serverapp.bot-build-registry`, implemented by `BotBuildRegistryRoleComponentFactory` in the optional DataWarehouse integration. The host supplies its storage path and resource bounds; the component opens the durable file store, reconstructs the DataWarehouse hot catalogue, serves exact-build lookup/registration/eligibility operations under bounded leases, reports hot-catalogue availability separately from backing-store health, and drains before stop. Its contract suite proves registry-state recovery after a component restart. Execution-host failures now use bounded stage/failure-code/exception-type/HRESULT diagnostics without copying exception messages or stack traces into routine observations. Drain and stop outcomes are correlated to the workflow run; disposal failures remain retryable without repeating an already-confirmed component stop. Optional `IServerRoleHostedComponentLifetime` implementations now expose a natural-completion task through `GetRoleCompletionSnapshot(runId)`: Running, unexpected normal exit, unexpected fault/cancellation, or Stopped. Fault observations retain only exception type and HRESULT; they never copy exception messages or stack traces. The optional notification adapter captures natural completion and publishes an ordered host observation; expected stop is suppressed, while unexpected completion after failed/timed-out stop or failed host disposal is observed exactly once and the role reservation remains held until stop confirmation. Disposal retries preserve the notification subscription until all active roles are stopped. Observer failures are isolated and counted without changing readiness, workflow outcome, or lifecycle. This is in-process notification, not automatic restart, restart reconciliation, or OS process supervision. Exact-head CI [#1406](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49462491841) passed the failed-stop and timed-out-stop completion contracts. Exact-head [ServerApp CI #1059](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48472522126) passed on `4e217b28fd2e2a4dcc0c80d5ae8a1eaed356b241`, including the new redaction, diagnostic-bound, lifecycle-observation, and disposal-retry checks. For components implementing `IServerRoleHostedWorkComponent`, drain closes admission and waits for existing leases before calling the component's drain method. Capacity and post-drain requests are rejected; a timed-out drain remains closed and can be retried after outstanding work releases its lease. Host-queryable role health, correlated observations, the five-second cooperative health-observation deadline, bounded-work admission/drain, and host-queryable admission snapshots passed exact-head CI [#977](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929304) on `2342212c75b55c023c9433192fc28e4348ab78c0`; the latest exact-head ServerApp CI [#1024](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47999770981) passed on development revision `4b45e206d782d15e1c33279d314a7c724884f54a`, including the hosted bot-build registry role, host-owned factory allowlist rejection, and DataWarehouse integration contracts. Pages artifact [#46](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48472942184) passed manifest validation, Jazz Hands stamping, and static upload on page revision `852909b0e68e78756b621bc4ba2267c18cdb4b6b`; deployment was skipped. Health timeout is reported as `Unhealthy`; health and work-drain deadlines rely on cooperative cancellation and cannot terminate an uncooperative in-process component. This remains an in-process contract, not a production health endpoint or remote fleet signal; a database-free file store for the bot-build registry; deterministic in-process simulation messaging and hosted demonstrations; and game-neutral competition/session contracts. These are not a production fleet platform. The loopback-only `ServerApp.Host` now composes separate human/producer authentication, Profiles identity resolution, durable dispatch mapping and provisional CiAi notice receipt on `development`. Independent provider observation, artifact-byte/workflow-provenance verification, durable evidence acceptance, governed human approval, and the replay-safe evidence-to-Execution transition remain incomplete. PR #24 remains a diverged donor, not a merge candidate; the repository LLM lifecycle journal and process-level proof have been selectively ported to `development`, while the remaining ADP host work still requires contract-by-contract review. Never merge the donor wholesale. The Operations Control Room and its opening sequence are now source-implemented on `development`; PR #28 remains a historical donor, not a required merge. PR #23 likewise remains a lifecycle donor/history branch after selective porting. No production listener, live identity provider, distributed scheduler/broker, OS child-process supervisor, or deployed service is claimed. Domain-neutral aggregate/event persistence remains a design exploration only: City validation confirms the host/domain split, but audit-envelope, idempotency recovery, snapshot, cursor, and ambiguous-commit semantics must be settled before a generic contract is implemented. See the [Aggregate Store Design](docs/DOMAIN_AGGREGATE_STORE_DESIGN.md) and [ServerApp Domain Charter](docs/SERVERAPP_DOMAIN_CHARTER.md) for the ownership map, maturity matrix, and exact evidence boundaries.

Pages build and publication details, including local-route/anchor validation and the explicit deployment gate, are in [Pages build and publication](docs/PAGES_DEPLOYMENT.md).

This document follows the Workshop's [Documentation Standard](https://github.com/TrentBest/TheSingularityWorkshop.FSM_COS/blob/master/DOCUMENTATION_STANDARD.md). See [Agent Onboarding](AGENTS.md) before contributing.

## Pages and runtime boundary

GitHub Pages currently serves a static client; it does not run ServerApp. The Operations Control Room uses `site/operations/experience.manifest.json` for its opening sequence, topology, fourteen status cards, twenty-two evidence gates, work lifecycle, authority panel, and navigation. It presents the durable execution-observation journal as a CI-verified, opt-in host capability and the Profiles identity-binding store as durable mapping persistence—not as live feeds or authentication. The Pages workflow validates the manifest and stamps exact build provenance. The executable host is loopback-only and is not running as a public service; no remotely reachable operations API or live fleet telemetry is claimed. See [host configuration](docs/SERVERAPP_HOST_CONFIGURATION.md), [the experience brief](docs/SERVERAPP_EXPERIENCE_BRIEF.md) and [domain charter](docs/SERVERAPP_DOMAIN_CHARTER.md).

## HO model railway session boundary

ServerApp now has a source-pinned Physics adapter and a process-local authoritative session coordinator for the HO electric train stepper. The coordinator accepts bounded throttle/brake/direction intent, advances one fixed Physics step, preserves signed reverse motion, and makes exact retries idempotent. A separate write-through JSONL journal records accepted commands and observation envelopes, but crash replay and coordinator-to-journal integration are still open. The model profile remains illustrative, the browser player is not yet connected to this host session, and no public transport is exposed. See [Railway Simulation Session](docs/RAILWAY_SIMULATION_SESSION.md) for the ownership map, implemented contracts, limitations, and next proof gates.

## 🟦 01 — What is ServerApp?

ServerApp is intended to make server capabilities declarative and repeatable. A validated manifest describes a server role, dependencies, configuration, and resource requirements. ServerApp should resolve trusted artifacts, select capacity, activate the role, and report readiness.

The long-term target is to bring a required server role online as quickly as practical without bespoke engineering for every deployment. Startup and readiness latency must be measured; "instantaneous" is an engineering goal, not a current guarantee.

## 🟣 02 — Why a fleet of distinct roles?

The Workshop vision includes landing-experience hosts, settings/social/hangouts/chat services, persistent Workshop domains and Singularity Central Station, domain facades, login and authentication services, client I/O gateways, Experience compute hosts, and rendering servers.

These roles have different security, state, scaling, and resource requirements. They may be co-located when safe and scaled independently when necessary. ServerApp should not turn them into one undifferentiated backend.

## 🩵 03 — Architectural boundaries

| System | Responsibility |
|---|---|
| FSM_COS | Runtime composition from a host-supplied catalog; returns RuntimeAssembly to its host. |
| FSM_API | State/context and process-group execution primitives. |
| AnyApp | Desktop host and presentation. |
| WebApp | Browser-facing host and presentation. |
| ServerApp | Host-side provisioning, policy, persistence, role operations, and bounded routing; see the domain charter for maturity boundaries. |
| Execution | Owns provisioning workflow execution and lifecycle; the composed ServerApp workflow runs FSM_COS composition and role activation as registered steps. |
| Renderer | Visual output representation and potential reduction of server computation/traffic. |
| Domains | External identity/facade and policy for Experiences. |
| Experiences | Interactive content and runtime state. |

A landing Experience must expose interactable transfer points for Social, Settings, Hangouts, Exit, Domains, and Workshop. Its visual theme may vary—from a garden to a maze—but the required destinations must remain clearly denoted and operable.

See [Architecture](docs/ARCHITECTURE.md) and [Founding Fleet Notes](docs/SERVER_FLEET_MODEL.md) for the full model.

## 🟢 04 — Fleet and Competitive Ladder Labs

The [Operations Control Room source](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/blob/development/site/operations/index.html) is the evidence-first host cockpit: it explains ServerApp's operational boundary, role lifecycle, bounded-work admission snapshots, and current proof gates. Latest successful Pages artifact [#114](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49468531256) passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload with fourteen status cards and twenty-two evidence gates; artifact `16846360909` (31,660 bytes, SHA-256 `e7d3ad2767a3a9460d8dccc2fedeb53b551670588f78a3308f4913e66cd294ba`), deployment skipped. The artifact remains static and does not host a ServerApp process. Its generated `build.json` records the exact Pages source SHA and run provenance. The silent five-beat opening includes Skip/Replay and a reduced-motion static summary. The page is in `development`; no public Operations route is claimed as newly deployed. It remains a static engineering snapshot, not live fleet telemetry.

Enter the interactive [ServerApp Fleet Lab](https://trentbest.github.io/TheSingularityWorkshop.ServerApp/). Experiment with host counts, CPU and memory budgets, workload profiles, and first-fit placement. The browser simulation is illustrative; it does not connect to or provision real hosts.

The [Competitive Ladder Lab](https://trentbest.github.io/TheSingularityWorkshop.ServerApp/competitive-ladder/) demonstrates the StarCraft II competition model: formats, creator-owned bot identities, immutable builds, and 1v1 admission. It is a static simulation, not a live ladder or game-session host. The current source-backed implementation and CI evidence are documented in [Competitive Ladder Composition](docs/COMPETITIVE_LADDER_COMPOSITION.md).

## 🟦 Open the repository in Visual Studio

Open `ServerApp.sln` from the repository root in Visual Studio Community 2026. The default solution includes Core, CLI, MachineReport, and dependency-free Core ContractChecks. The optional DataWarehouse adapter and its integration checks are built separately when that capability is needed.

The default ServerApp solution and core contract checks do not require DataWarehouse or the file store. The fixed-record DataWarehouse catalogue and durable file store are isolated integrations with dedicated contract-check executables. CI checks them explicitly, without making either a dependency of every ServerApp consumer.

To build the dependency-free core:

```powershell
dotnet build .\ServerApp.sln --configuration Release
dotnet run --project tests/ServerApp.ContractChecks/ServerApp.ContractChecks.csproj --configuration Release
```

To build and exercise the database-free file store (it has no external dependencies), run:

```powershell
dotnet build .\src\ServerApp.FileStore\ServerApp.FileStore.csproj --configuration Release
dotnet run --project tests/ServerApp.FileStore.ContractChecks/ServerApp.FileStore.ContractChecks.csproj --configuration Release
```

The file store is intentionally outside the default solution. It is an opt-in host-storage adapter; the host opens it through `IBotBuildRegistryStore` and supplies it to `DurableBotBuildRegistry.OpenAsync`.

To opt into the DataWarehouse integration, check out its pinned source and run its dedicated build and checks:

```powershell
git clone https://github.com/TrentBest/TheSingularityWorkshop.DataWarehouse.git _deps/TheSingularityWorkshop.DataWarehouse
git -C _deps/TheSingularityWorkshop.DataWarehouse checkout a019d006dbb2eb4cb525cd3977c9eafaf6eee616
dotnet build .\src\ServerApp.DataWarehouse\ServerApp.DataWarehouse.csproj --configuration Release
dotnet run --project .\tests\ServerApp.DataWarehouse.ContractChecks\ServerApp.DataWarehouse.ContractChecks.csproj --configuration Release
```

`src/ServerApp.Core/GameSessionContracts.cs` defines the game-neutral session adapter boundary and coordinator. It requires the injected adapter to establish Ready before a match session is reported ready, pins the adapter version from the immutable match assignment, and validates subsequent lifecycle transitions. The actual StarCraft II session MicroBundle belongs in the existing [Experiences repository](https://github.com/TrentBest/TheSingularityWorkshop.Experiences); no separate SC2 repository is needed.

The bot-build registry now has a concrete database-free file store in `src/ServerApp.FileStore`. It appends checksummed binary revision frames containing only changed registrations/removals, arbitrates writers across processes, performs revision compare-and-swap, and flushes before acknowledging a commit. Startup validates a compact checkpoint and replays the journal; an incomplete final frame is treated as a torn tail, while complete corruption and unknown schema versions fail closed. `CompactAsync` installs a full checkpoint before rotating the journal. The DataWarehouse coordinator still commits durable state before publishing its replacement hot catalogue. The store and hosted registry adapter are intentionally outside the default solution and are built/tested explicitly by CI, preserving dependency-free ServerApp Core consumers. `BotBuildRegistryRoleComponentFactory` registers only the exact `serverapp.bot-build-registry` role; the host supplies its directory, capacity, page size, and maximum in-flight operations. The role is an in-process component, not an HTTP endpoint or a production fleet service. Its disk-recovery contract checks are in `tests/ServerApp.FileStore.ContractChecks`; they passed in ServerApp CI [run #816](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47688417872) on development revision `4d6f6f67cd8fd3945b58858db187d0a7d9f68308`, alongside the Core, DataWarehouse integration, and Execution host contract checks. This verifies the checked contract suite on that CI runner; it is not a blanket production-durability claim or proof of arbitrary/shared/network filesystem semantics. See [Competitive Ladder Composition](docs/COMPETITIVE_LADDER_COMPOSITION.md) and issue [#9](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/9).

ServerApp.FileStore also implements Profiles' `IProfileExternalIdentityBindingStore` through `FileProfileExternalIdentityBindingStore`. The append-only version-1 JSONL journal maps exact provider-qualified issuer/subject pairs to `ProfileId`, flushes accepted records, serializes concurrent store instances with an exclusive lock file, retains removal tombstones, and fails closed on hash-chain tampering or an incomplete tail. Contract checks cover restart recovery, removals, concurrent uniqueness, issuer scoping, tampering, and torn-tail rejection; exact-head CI [#1293](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49150188788) passed. This is persistence only: Profiles remains provider-neutral, and the host must authenticate and authorize before creating or removing a binding. The journal is unkeyed, plaintext, currently has no compaction/retention, and is not a production identity provider. See the [External Identity Binding Store contract](docs/EXTERNAL_IDENTITY_BINDING_STORE.md) and [CiAi Host Integration Boundary](docs/CIAI_HOST_INTEGRATION.md).

The Execution host integration and its contract checks remain source-integrated projects that additionally require the other pinned repositories under `_deps`; CI checks those separately.

## 🟢 05 — Inspect a deployment machine

The dependency-free `ServerApp.MachineReport` utility gathers OS/build architecture, CPU, physical memory, graphics adapter, installed .NET SDKs/runtimes, storage capacity, and active network interfaces. It copies the report to the clipboard when a supported clipboard utility is available. Review the output before sharing: it includes the computer name and private LAN IPv4 addresses, but does not collect usernames, credentials, serial numbers, MAC addresses, file listings, or public-IP lookups.

```bash
dotnet run --project src/ServerApp.MachineReport/ServerApp.MachineReport.csproj --configuration Release
```

Run this on the intended ServerApp host machine, then paste the copied report into the conversation. The utility only reads system information; it does not install software or change machine settings.

## 🟢 06 — See it in a minute

The local manifest-to-ready proof and the first Execution workflow host integration are source-implemented. With the .NET 10 SDK, run the diagnostic Core checks:

```bash
dotnet run --project src/ServerApp.Cli/ServerApp.Cli.csproj -- examples/diagnostic-ready.serverapp.json
dotnet run --project tests/ServerApp.ContractChecks/ServerApp.ContractChecks.csproj
```

To build and run the composed Execution/FSM_COS integration checks, first place the other five source repositories at the exact revisions used by CI (DataWarehouse is listed above):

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
dotnet run --project tests/ServerApp.ExecutionHost.ContractChecks/ServerApp.ExecutionHost.ContractChecks.csproj --configuration Release -p:WorkshopUseRepositorySources=true
```

The nested FSM_API checkout is the same exact source revision as the sibling `_deps/FSM_API` checkout: `Execution.Workflow.csproj` resolves it from `_deps/FSM_Execution/fsm-api`, while FSM_COS resolves the sibling path. The remaining CI-only source pins for Profiles and CiAi are listed in [CiAi Host Integration Boundary](docs/CIAI_HOST_INTEGRATION.md).

The diagnostic adapter and composed role adapters are in-process fixtures; the composed contract checks exercise actual FSM_COS composition and Execution workflow execution, but they open no network port and do not prove repository-backed artifact verification or production/distributed hosting. See [Server Role Manifest](docs/SERVER_ROLE_MANIFEST.md) and [Execution Integration](docs/EXECUTION_INTEGRATION.md) for boundaries and limitations.

## 🟪 07 — Documentation and next steps

- [ServerApp Domain Charter](docs/SERVERAPP_DOMAIN_CHARTER.md) — host responsibilities, cross-repository handoffs, capability maturity, and evidence matrix.
- [Security Gauntlet and SURPS](docs/SECURITY_GAUNTLET_AND_SURPS.md) — authorized adversarial scenarios, bounded-security properties, evidence requirements, and the immersive security-experience roadmap.
- [ServerApp Experience Brief](docs/SERVERAPP_EXPERIENCE_BRIEF.md) — draft StoryBuilder coordination brief; owner review and visual acceptance are pending.
- [OpenClaw Capability Host Contract](docs/OPENCLAW_CAPABILITY_HOST_CONTRACT.md) — historical proposal only; explicitly backburnered and not an active integration target.
- [Architecture](docs/ARCHITECTURE.md) — system boundaries, server roles, provisioning model, and proof sequence.
- [Deterministic Simulation Message Fabric](docs/SIMULATION_MESSAGE_FABRIC.md) — the first in-process message transport contract, ordering, expiry, duplicate handling, evidence, and limits.
- [Execution Integration Boundary](docs/EXECUTION_INTEGRATION.md) — selected execution ownership, actual source contracts, and the first integration proof.
- [Founding Fleet Notes](docs/SERVER_FLEET_MODEL.md) — captured product vision and role inventory.
- [Server Role Manifest](docs/SERVER_ROLE_MANIFEST.md) — first manifest contract and local provisioning proof.
- [Documentation Index](DOCUMENTATION_INDEX.md) — repository documentation map.
- [Agent Onboarding](AGENTS.md) — branch, architecture, evidence, and contribution rules.

The repository now contains source-backed local provisioning, a host-owned graceful role lifecycle with an in-process allowlisted component adapter, and bounded in-process demonstrations for the deterministic simulation message fabric, a hosted market-economy scenario, and an autonomous virtual survey swarm. These demonstrations exercise domain and coordination concepts inside controlled simulations; they do not establish a durable/distributed broker, live financial service, physical swarm, persistent-world fleet, or production host. The next platform work is to supply a real role component, durable observation/audit delivery, trusted artifact acquisition and verification, process supervision, and multi-process hosting contracts before claiming distributed operation. Authentication, multi-host scheduling, persistent worlds, rendering transport, and production deployment remain separate milestones with independently verified contracts.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop avatar" width="200" /></p>


## Simulation demonstrations

- [Deterministic Simulation Message Fabric](docs/SIMULATION_MESSAGE_FABRIC.md) — process-local, virtual-time message routing with explicit identity and delivery traces.
- [Hosted Market-Economy Simulation](docs/HOSTED_MARKET_ECONOMY_SIMULATION.md) — the Economy reference ledger scenario routed to ServerApp institution participants. This is an in-process simulation proof, not a live financial system.
- [Autonomous Swarm Simulation](docs/AUTONOMOUS_SWARM_SIMULATION.md) — bounded, deterministic coordination of benign virtual survey agents; no physical device control or actuation.
