## Current checkpoint — 2026-12-12 (stable completion observation)

- **Implementation:** [68ca3a87](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/68ca3a877640ba47cd08305f15ae83113a69c84e) captures an optional hosted component's natural-completion Task once during startup, observes a faulted task, and stores the task on the active component record. Completion queries reuse that stable reference rather than re-reading a component-controlled property.
- **Regression contract:** [79f2bf26](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/79f2bf26e751471a1e3ed5d014597d2bbb54a254) asserts that repeated Running/Faulted snapshots read the lifetime property exactly once, while exception messages remain excluded and workflow success/readiness remain unchanged.
- **Verification:** exact-head ServerApp CI [#49033378660](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49033378660) passed all solution builds and Core, DataWarehouse, file-store, and Execution-host contract checks.
- **StoryBuilder:** its .NET/browser/persistence workflow [#49032870286](https://github.com/TrentBest/StoryBuilder/actions/runs/49032870286) and roster Pages/CiAi validation [#49032870474](https://github.com/TrentBest/StoryBuilder/actions/runs/49032870474) passed; deployment was skipped.
- **Boundary:** this is stable, queryable in-process completion observation—not proactive monitoring, an event/notification service, OS process supervision, or active-role restart recovery. The Operations Control Room remains a static Pages artifact, not a running ServerApp process.

## Current checkpoint — 2026-12-12

- **Latest documentation/source checkpoint:** README [`6b982421`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/6b982421669c4f3a47df63b8eabb7c8d2dcdc602), charter [`fced562b`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/fced562b7f754ebb8c427701e0328e9c4dc6cb4f), and experience brief [`c7a218d8`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/c7a218d8a663b3dc63f0b6c42c84d7fa350904ad) passed exact-head full solution/contract CI [#49032574796](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49032574796). Core, Economy, DataWarehouse, file-store, and Execution-host build/contract steps all passed.
- **Latest Operations Control Room manifest:** [`178f7d85`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/178f7d8585f599e6deff45e88f449ae0129d18aa) pins that exact documentation checkpoint and CI in the latest-verification card. Pages [#49032704841](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49032704841) passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload; deployment was skipped. This is a validated artifact, not a public deployment.
- **Browser acceptance:** automated Chromium checks cover manifest/build provenance, six status cards, Skip/Replay, short desktop/mobile overflow, reduced motion, keyboard focus containment/restoration, and current operations layout. The earlier 481px document width at a 390px viewport was fixed; subsequent runs pass. Owner visual review and browser-zoom review remain open.
- **Runtime boundary:** optional hosted-component natural completion is queryable through `GetRoleCompletionSnapshot(runId)`; snapshots report Running, unexpected exit/fault/cancellation, or Stopped with exception type/HRESULT only. This is not proactive monitoring, OS process supervision, or active-role restart recovery. Registry-data recovery remains distinct from active-role recovery.
- **Issue #7:** its body now records implemented in-process lifecycle, the first host-registered bot-build registry role, queryable completion snapshots, and remaining proactive notification/resource-cleanup/reconciliation work.
- **StoryBuilder coordination:** roster revision [`6b065952`](https://github.com/TrentBest/StoryBuilder/commit/6b065952a4605f969653d928d4be2eeb3b5abafa) records ServerApp's latest manifest and Pages evidence. StoryBuilder .NET/browser/persistence validation [#49032449579](https://github.com/TrentBest/StoryBuilder/actions/runs/49032449579) and Pages/CiAi validation [#49032449555](https://github.com/TrentBest/StoryBuilder/actions/runs/49032449555) passed; deployment was skipped. StoryBuilder Sith Policy remains fail-closed.
- **Issue #29:** the manifest provenance and StoryBuilder handoff are recorded in issue comments. The shared schema/route contract—repository identity, canonical routes, evidence provenance, schema version, and explicit static-vs-live declarations—remains open.
- **Branch policy:** ServerApp still has seven refs. Sith Policy [#49032704675](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49032704675) fails closed because the canonical target remains exactly `development` + `master`. Extra refs are preserved for owner-led selective reconciliation.
- **Not claimed:** public listener, authenticated remote operations, live fleet telemetry, production hosting, generic aggregate store, active-role restart recovery, or deployed Pages site.
- **Authority:** no merge, release, package publication, deployment, privileged dispatch, secret/credential setup, force-push, or branch deletion.

## Immediate resume sequence

1. Continue issue #7 with a host-owned notification policy and resource-specific failure-injection tests; preserve the distinction between queryable completion and proactive monitoring.
2. Define active-role restart/reconciliation separately from bot-build registry-data recovery.
3. Continue issue #29 with a versioned StoryBuilder/CiAi manifest contract, including route and evidence validation while keeping repository-owned technical truth.
4. Resolve aggregate-store envelope, idempotency recovery, snapshot ownership, cursor retention, and ambiguous-commit semantics before introducing Core contracts.
5. Keep production listener, identity provider, credentials, public exposure, publication, and branch deletion as explicit owner decisions.

## Historical checkpoint — 2026-12-07

- Latest exact-head ServerApp CI [#977](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929304) passed on `2342212c75b55c023c9433192fc28e4348ab78c0`. It covers host-queryable role health, correlated observations, cooperative health deadlines, bounded hosted-work admission, host-queryable admission snapshots, admission closure, in-flight drain, and retry after timeout.
- `ServerRoleHostedWorkAdmission` provides a non-queuing finite concurrency gate with idempotent work leases and accepted/rejected/in-flight snapshots. The composed host now exposes `GetRoleWorkSnapshot(runId)` through an optional adapter contract; it returns admission-open, in-flight, accepted, and rejected counters without mutating the gate. Optional `IServerRoleHostedWorkComponent` implementations are closed to new work and drained by the host adapter before the component's own drain method runs. The timeout test proves the gate remains closed and drain can be retried after the outstanding lease is released.
- Health observation defaults to a five-second deadline and reports timed-out providers as `Unhealthy`. Both health and work-drain timeouts depend on cooperative cancellation; neither can terminate an uncooperative in-process component or process.
- Operations Control Room Pages artifact [#29](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929846) passed build/upload for site revision `2342212c75b55c023c9433192fc28e4348ab78c0`; deployment was skipped. The refreshed cockpit shows health, bounded work admission, and the Admit → Close → Drain → Stop sequence. Browser responsive/zoom/keyboard review and owner approval remain open.
- Latest ServerApp Sith Policy [#794](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929244) failed: seven branches remain (`development`, `master`, and five noncanonical refs). Preserve all five for selective reconciliation; branch deletion remains owner-controlled.
- StoryBuilder roster revision `d2eef36d5d4c8beae40dccf3b84cf82912b29f58` passed Pages artifact validation [#481](https://github.com/TrentBest/StoryBuilder/actions/runs/47944241995), with deployment skipped. .NET CI [#1746](https://github.com/TrentBest/StoryBuilder/actions/runs/47944241648) passed and Sith Policy #994 failed because the required branch pair is not satisfied.
- Issue #7's next runtime milestone is now to apply the bounded-work contract to a meaningful host-registered component with real domain work, explicit resource ownership, diagnostic capture, and observable failure. Current components remain deterministic in-process contract fixtures, not a live production service.
## Verified source and experience boundaries

- Latest exact-head code, documentation, and Operations Control Room revision: `2342212c75b55c023c9433192fc28e4348ab78c0`; exact-head ServerApp CI #977 and Pages artifact #29 passed; deployment was skipped.
- The current Operations Control Room artifact is #29 for site revision `2342212c75b55c023c9433192fc28e4348ab78c0`; artifact build/upload passed and deployment was skipped. Browser responsive/zoom review and owner approval remain open.
- The five extra refs are `feature/adp-approval-queue-host`, `feature/adp-oidc-host-auth`, `feature/serverapp-operations-control-room-pages`, `fix/prevent-duplicate-active-role-instances`, and `work/candidate-scoped-composition-sessions`. Preserve them for selective reconciliation; the owner controls deletion.
- Development source includes bounded manifest validation/provisioning, in-memory dependency/capacity planning, Execution → FSM_COS composition, host-owned graceful role lifecycle, allowlisted in-process components, host-queryable health observations with cooperative deadlines, bounded hosted-work admission with tracked leases and drain/retry, a database-free file-backed bot-build registry, deterministic process-local simulation messaging, hosted Economy/swarm simulations, and game-neutral competition/session contracts. Production hosting, durable active-role restart/reconciliation, OS process supervision, distributed routing/scheduling, and a live listener are not established.
- PR #23 remains a lifecycle donor/history branch after selective porting. PR #24 contains ADP approval/OIDC/evidence-host work but is not integrated; its tests do not prove live signed-token exchange or the complete notice → independent provider observation → immutable packet → accepted evidence → durable lifecycle path.
- StoryBuilder's [Repository Cinematic and Navigation Contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/REPOSITORY_CINEMATIC_AND_NAVIGATION_CONTRACT.md) and [Repository Experience Roster](https://github.com/TrentBest/StoryBuilder/blob/development/docs/REPOSITORY_EXPERIENCE_ROSTER.md) remain the shared visitor-story references. ServerApp owns its technical truth and its Operations Control Room portrayal; StoryBuilder coordinates narrative continuity, not engineering evidence.
- No merge, release, package publication, production deployment, privileged dispatch, secret/credential setup, force-push, or branch deletion is authorized by this checkpoint.

## Immediate resume sequence

1. Refresh StoryBuilder's ServerApp roster row with exact-head CI #972 and the next Pages artifact after its build/upload validation. Its latest roster revision `d2eef36d5d4c8beae40dccf3b84cf82912b29f58` passed Pages #481 and .NET #1746; Sith #994 remains noncompliant.
2. Complete browser review at wide/short, zoomed, and narrow/mobile sizes; verify Skip/Replay, reduced motion, keyboard focus, and status/evidence reachability.
3. Supply the first meaningful host-registered role component and prove health, drain, stop, retry, and cleanup without implying OS process supervision or distributed operation.
4. Reconcile PR #24 against current CiAi/Execution contracts; prove the authenticated notice → independent provider observation → immutable packet acceptance → durable lifecycle transition before claiming live ADP.
5. Compare PR #3's candidate-scoped composition/hash/closure design with current MicroBundleDomain and FSM_COS contracts; avoid resurrecting retired host APIs.
6. Keep production listener, identity provider, provider credentials, public exposure, publication, and branch deletion as explicit owner decisions.

## Current checkpoint — 2026-11-21

- The owner explicitly authorized moving the theoretical financial market and autonomous-swarm demonstrations toward executable simulation.
- Current first proving path: deterministic multi-institution market economy, then reuse the same bounded participant/message contracts for a simulated autonomous swarm.
- ServerApp issue [#15](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/15) tracks the shared simulation participant/message-fabric foundation.
- Economy issue [#30](https://github.com/TrentBest/TheSingularityWorkshop.Economy/issues/30) tracks the deterministic multi-institution market simulation.
- ServerApp now has source for `src/ServerApp.Core/SimulationMessageFabric.cs`: host-registered participants, finite accepted-message vocabularies, run-scoped envelopes, deterministic virtual-step/enqueue ordering, expiry, duplicate-ID handling, handler-failure isolation, and trace evidence. It is process-local, volatile, single-host, sequential, and not a distributed broker. Six new contract checks are included in the Core suite, which passed in exact-head CI #876.
- Economy now has source for `MarketEconomyScenario.Run()`, using the existing `SimulationLedger` for a fictional central-bank treasury, commercial-bank clearing/reserves, employer, household deposit, and merchant. Five scenario tests and a guide are present; the Core contract suite passed in exact-head CI #876. The first scenario does not implement lending, deposit creation, securities, or external settlement.
- Ownership remains explicit: Economy owns economic meaning and ledger semantics; ServerApp owns participant hosting and coordination; FSM_COS composes; FSM_Execution executes host-authored workflows; CiAi is the development/research plane, not runtime authority.
- Branch inventory currently includes `development`, `master`, and the pre-existing `work/candidate-scoped-composition-sessions` branch associated with PR #3. Do not delete that branch while its PR work remains unresolved. The permanent target remains exactly `master` and `development`.
- No NuGet publication, public endpoint exposure, production deployment, merge to `master`, release, or branch deletion is authorized by this checkpoint. The new authorization covers building and validating the simulation capabilities, not claiming production readiness.

## Current checkpoint — 2026-11-12

- Repository: [TheSingularityWorkshop.ServerApp](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp).
- Active work branch: `development`; `master` remains the released/stable baseline.
- Branch inventory last inspected: `development`, `master`, and the pre-existing `work/candidate-scoped-composition-sessions` branch. The owner controls branch deletion.
- Current workstream: StarCraft II competitive ladder hosting, with DataWarehouse deliberately adopted as the hot in-memory catalogue technology to showcase and harden it.
- ServerApp owns hosting/competition operations; SingularityBot remains independent player intelligence. FSM_COS composes approved MicroBundles, FSM_Execution executes host-authored workflows, and FSM_API remains the state/context/process-group primitive.
- No NuGet publication, merge to `master`, external release, production deployment, public ladder endpoint exposure, or branch deletion is authorized by this checkpoint.

## Competitive ladder implementation

- `src/ServerApp.Core/CompetitionContracts.cs`: competition definitions, match formats, immutable bot-build references, match participant assignments, and fail-closed assignment validation. Initial topology vocabulary includes 1v1, 2v2, FFA, 3v3, 4v4, and 2v2v2.
- `src/ServerApp.Core/MatchAdmissionService.cs`: host-independent 1v1 admission resolves exact bot identity + immutable build ID, accepts only Eligible builds, and snapshots the selected build identities before launch. It does not queue, launch, or rate matches.
- `src/ServerApp.DataWarehouse/DataWarehouseBotBuildCatalog.cs`: DataWarehouse-backed fixed-record hot catalogue. Shelf access is serialized at the adapter boundary; handles/native addresses do not escape; dirty snapshots and revision-safe acknowledgements are supported. This is process-local hot storage, not durability.
- `src/ServerApp.Core/BotBuildRegistryStoreContracts.cs`: immutable domain snapshot and host-owned atomic compare-and-swap store contract. Every snapshot construction must supply schema version 1 explicitly; stores must reject missing metadata, migrate supported older payloads, and reject unknown versions. Revision tokens are store-wide versions, not DataWarehouse handles.
- `src/ServerApp.DataWarehouse/DurableBotBuildRegistry.cs`: candidate catalogue is built and validated off to the side, the host store commits first, and only then is the replacement hot catalogue made visible. Failed writes and revision conflicts leave the previous catalogue visible; stale instances can call `ReloadAsync`.
- `src/ServerApp.Core/GameSessionContracts.cs`: game-neutral `IGameSessionAdapter` contract and process-local `GameSessionCoordinator`. The host assigns session IDs, pins adapter version to the immutable match assignment, requires explicit Ready, rejects duplicate match starts and illegal/stale lifecycle transitions, and records Aborted/Failed outcomes on cancellation or stop. No SC2-specific process/client adapter or durable session history is implemented yet.
- `tests/ServerApp.ContractChecks/Program.cs`: 33 core contract checks cover manifest/provisioning, placement, competition contracts, and 1v1 admission without a DataWarehouse dependency.
- `tests/ServerApp.DataWarehouse.ContractChecks/`: 14 optional integration checks cover fixed-record catalogue behavior, scale/concurrency, durable-first visibility, restart reconstruction from a store snapshot, write failure, eligibility persistence, and stale-revision recovery.

## Durability boundary — database-free file storage

- **Architecture decision: no databases.** ServerApp will not introduce a database engine, database service, ORM, or database dependency for the bot-build registry. Storage is optimized for runtime performance and simple recovery, not minimum disk consumption.
- `src/ServerApp.FileStore/FileBotBuildRegistryStore.cs` now implements the concrete host-owned file store behind `IBotBuildRegistryStore`, with no database or third-party package dependency. Each revision is a checksummed binary journal frame containing only changed registrations and removals. Writer arbitration uses an exclusive lock file; expected revision is checked after acquiring the lock; a complete frame is flushed before `Committed` is returned.
- `LoadAsync` validates the checkpoint and every complete journal frame, replays strictly sequential revisions, truncates only an incomplete final frame, and fails closed on complete bad framing/checksum or unsupported schema. `CompactAsync` writes and flushes a full checkpoint, atomically installs it, then truncates the journal; replay safely skips old journal frames if a crash occurs between checkpoint installation and journal truncation.
- `tests/ServerApp.FileStore.ContractChecks/` adds seven disk-backed checks for restart, deltas/removals, competing instances, torn tails, corruption, compaction, and schema rejection. CI now builds and runs this project explicitly. The seven-check suite passed in exact-head CI #876. This is bounded contract evidence, not a guarantee of crash durability on every target filesystem.
- DataWarehouse remains the fast process-local hot catalogue. The host-owned file store is authoritative; startup validates its checkpoint/journal and rebuilds DataWarehouse shelves. Never persist DataHandle values, shelf slot indexes, or native addresses as durable identity.
- File-store commits must arbitrate writers, verify the expected store revision, durably flush a complete checksummed journal record before reporting Committed, and never throw after a commit has taken effect. A revision conflict requires reload before retry.

## Verification and sequencing

- Earlier evidence remains valid only for its cited revisions: ServerApp CI run [#43184712816](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/43184712816) passed for the earlier DataWarehouse integration revision, and Pages run [#43184712477](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/43184712477) passed for its corresponding revision.
- The current authored suites contain 62 checks: 41 dependency-free Core checks, 14 DataWarehouse integration checks (including file-backed registry/DataWarehouse restart reconstruction), and 7 standalone file-store checks. CI builds and runs the two optional integration projects explicitly. Exact-head CI #876 passed all three suites at `84c950e3e177b589c84fb19ecd8a027639dc606c`: 41 Core checks, 14 DataWarehouse integration checks, and 7 file-store checks. The separate Execution host contract checks also passed in the same workflow.
- Sith policy is a publish/release gate, not a development/execution blocker. Extra branch cleanup remains owner-controlled.
- PR #3 remains draft, open, unmerged, and contains candidate-scoped composition/lifecycle work not yet on `development`. Do not duplicate that work or merge it without explicit authorization. Issue #7 lifecycle sequencing remains gated on PR #3.
- Issue #9 tracks durable persistence/recovery: [Persist and recover the DataWarehouse-backed bot-build catalogue](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/9).

## Resume sequence

1. Preserve direct development-branch work; inspect current source, tests, docs, workflows, and commit evidence before each implementation slice.
2. Keep the core host and its contract checks dependency-free. Build and verify DataWarehouse only through its explicit integration project and dedicated checks.
3. Run the new file-store contract suite in CI; fix compile/runtime failures before layering more behavior on top. Add failure-injection coverage for append interruption and checkpoint replacement, plus malformed/duplicate snapshot payloads and cross-process locking where the CI environment permits.
4. Review durability semantics on Windows and Linux, especially exclusive lock behavior, flush guarantees, and atomic checkpoint replacement. Do not claim stronger filesystem guarantees than the runtime/platform actually provides.
5. Integrate `FileBotBuildRegistryStore` into the ServerApp host configuration path so the configured server role opens the authoritative registry and rebuilds DataWarehouse before accepting registrations/admissions. Keep storage path and capacity in trusted host configuration, not client input.
6. Implement the StarCraft II game/session adapter as a versioned MicroBundle in the existing `TrentBest/TheSingularityWorkshop.Experiences` repository; no new repository is needed. ServerApp keeps generic competition hosting, registry, lifecycle, and result contracts; it does not own SC2 rules or bot strategy. A trusted ServerApp role definition maps the role manifest to approved bundle roots, then FSM_COS composes them.
7. Continue the 1v1 vertical slice only after the store/recovery boundary and host integration are proven, then add SC2 game-session supervision and authoritative result intake.
8. Keep 2v2, FFA, 3v3, 4v4, ratings, and multi-host operation staged behind real 1v1 evidence.

## Platform invariants

- FSM_COS owns composition; FSM_API provides state/context/process-group primitives; FSM_Execution owns host workflow execution/lifecycle.
- ServerApp provisions and operates server roles and composed applications; it does not become a second FSM_COS or absorb SingularityBot strategy.
- Preserve exact bot build identity and SHA-256 content provenance through admission and match records.
- The game-session host/adapter—not a bot's own claim—is the authoritative source of terminal match evidence.
- The bot-build registry now has a source implementation of file persistence; do not claim production durability until the new disk-backed checks pass and host startup/registration are wired to this store. Do not claim matchmaking, SC2 hosting, authoritative results, rating calculations, horizontal scaling, or live ladder availability until implemented and tested.

---
<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="200" /></p>
