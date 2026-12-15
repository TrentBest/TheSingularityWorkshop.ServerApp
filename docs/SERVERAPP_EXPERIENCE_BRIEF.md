**Draft — owner review pending**  
**Evidence refresh:** 2026-12-14 — Repository LLM lifecycle journal and process-level race/restart/lock tests are now on `development`; exact-head ServerApp CI [#49227392821](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49227392821) passed. Operations Control Room Pages browser acceptance and artifact upload passed [#49227392835](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49227392835), artifact `16723334559` (29,854 bytes); deployment was skipped. The source revision is `141582761ff83dd3ebcaa2ce39e6aadc003e1dd8`. The role-completion task remains host-queryable only: proactive notification, restart/reconciliation, and resource-specific failure-injection proof are not implemented. The current page remains a static 2D control-room instrument, not live telemetry or a spatial 3D console.  
**Evidence refresh:** 2026-12-14 — execution-observation delivery is serialized per provisioning run, with sequence allocation and synchronous callback delivery sharing one host-owned gate. Exact-head ServerApp CI [run 49222618648](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49222618648) passed on [`872d56e9`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/872d56e9cb1b1fe4b9275ada9807a171af3e214c), including the deterministic concurrent-delivery test that waits for the second health query to reach the observation boundary. Observer callbacks remain synchronous and must be fast/non-blocking. Operations Control Room artifact #98 passed static artifact validation and upload; deployment was skipped. Sith Policy run 49221342990 remains fail-closed because seven refs remain instead of exactly `development` + `master`. The host is loopback-only; no public listener, live fleet telemetry, independent provider-evidence acceptance, or production ADP handoff is claimed.

This brief is a technical/story coordination draft. It is not approval to publish the Operations Control Room or to claim live fleet behavior.

## Identity

- **Repository:** [TheSingularityWorkshop.ServerApp](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp)
- **Accountable owner:** ServerApp repository owner / implementation workstream
- **Purpose in one sentence:** ServerApp is the Workshop's host platform for the operations, persistence, and governance of approved server roles and remote-compute sessions.
- **Intended visitor:** Developers and operators evaluating how approved capabilities become provisioned, composed, operated, persisted, and governed.
- **What the visitor should understand after the opening:** ServerApp is the operational boundary around hosted roles; it coordinates FSM_COS composition and FSM_Execution workflows without replacing either, and its current evidence is bounded rather than a live production fleet.
- **Current Pages destination:** [ServerApp Fleet Lab](https://trentbest.github.io/TheSingularityWorkshop.ServerApp/) — a static GitHub Pages client, not a ServerApp process or live host connection.
- **Identity and authentication slice:** `FileProfileExternalIdentityBindingStore` implements Profiles' provider-neutral exact issuer/subject → ProfileId mapping contract using an append-only hash-chained JSONL journal. `ServerAppOidcAuthenticationExtensions` registers separate human and CiAi-producer JWT bearer schemes; the host resolver/authenticator enforce explicit authority/audience, issuer/subject, scope, repository, and allowlist policy. The mapping store is persistence, not authentication; the OIDC policy is a host primitive, not a configured production IdP or live endpoint. Latest exact-head CI [#1257](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49148027852) passes the authentication, Profiles identity-resolution, durable notice-receipt, and producer-only route/handler contract suites. See [External Identity Binding Store](EXTERNAL_IDENTITY_BINDING_STORE.md) and [CiAi Host Integration Boundary](CIAI_HOST_INTEGRATION.md).
- **First hosted role:** `BotBuildRegistryRoleComponentFactory` registers `serverapp.bot-build-registry` in the optional DataWarehouse integration. The host supplies storage/resource bounds; the component reconstructs the durable registry, exposes bounded operations, reports hot-catalogue availability (not a backing-store probe), and drains/stops. Exact-head ServerApp CI [#48954939076](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/48954939076) verifies the current full solution and contract suites, including restart recovery of registry data and rejection of unapproved role IDs. The Execution host also emits bounded, correlated lifecycle diagnostics without copying exception messages or stack traces; a disposal failure can be retried without repeating confirmed stop. This is in-process and does not expose a network listener.
- **Manifest-driven Operations route:** `site/operations/experience.manifest.json` owns the experience identity, static-runtime boundary, five-beat opening, source references, evidence links, topology, status cards, work lifecycle, evidence checks, authority panel, and navigation. `site/operations/index.html` renders those collections as the visitor-facing Control Room. The Pages workflow validates required collections, stamps `site/build.json` with the exact source SHA and workflow run, and the page now surfaces that generated provenance as direct links. This remains a static client, not a live ServerApp connection.
- **Operations Control Room source:** [site/operations/index.html](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/blob/development/site/operations/index.html) — implemented on `development`; public route not yet deployed. Original candidate history remains in [PR #28](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/pull/28).
- **Return path to the Workshop:** Link to StoryBuilder's [shared visitor contract](https://github.com/TrentBest/StoryBuilder/blob/development/docs/REPOSITORY_CINEMATIC_AND_NAVIGATION_CONTRACT.md); canonical public Workshop front-door URL still needs confirmation.

## Opening cinematic

**Premise:** The visitor arrives at a quiet operations station. A server role appears first as a bounded request, then becomes a validated plan, a composition handoff, and an evidence-gated operational capability. The scene reveals the difference between intent, placement, composition, readiness, and governed operation. The scene must not imply that the static page is connected to a live fleet.

**Target duration:** 20–45 seconds.

| Beat | Visitor sees / hears | Purpose | Evidence classification |
|---|---|---|---|
| Threshold | A quiet host station with several distinct role silhouettes and an empty operations board | Establish the operator's problem: turn approved intent into a reliable capability | Planned / illustrative |
| Reveal | A role manifest is validated; dependency and capacity planning appear as separate stages | Show ServerApp's host responsibility without implying a hardware reservation | Planned cinematic over source-backed concepts |
| Demonstration | A deterministic example moves through manifest validation, in-memory placement, FSM_COS composition, and explicit readiness evidence | Explain the implemented vertical slice and its fixture boundaries | Simulated illustration of CI-verified contracts |
| Identity | ServerApp identity and the operations / persistence / governance purpose appear | Make the repository's role memorable and precise | Factual statement |
| Invitation | The visitor opens the Operations Control Room panels, then follows source/test evidence or enters the Fleet Lab | Hand control to the visitor | Operations scene is a draft Pages candidate; Fleet Lab is an illustrative browser simulation |

- **Skip:** Implemented in the source opening overlay; available immediately and also closes the sequence with Escape.
- **Replay:** Implemented in the overlay and as a persistent `Replay opening` control in the Operations header.
- **Motion/accessibility:** Reduced-motion users receive a static summary instead of timed progression. The overlay traps keyboard focus while open and restores focus to the replay control when dismissed. Current Chromium browser acceptance [Pages #83](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49148242746) verifies Skip/Replay, reduced motion, keyboard focus containment/restoration, provenance links, and short-desktop/mobile overflow. Browser zoom, touch-specific review, and owner visual acceptance remain open.
- **Sound-off equivalent:** The intended opening must be fully understandable without audio; no voice or sound is required.
- **Captions / transcript:** If voice is later added, captions/transcript must carry all essential information.
- **Reduced-motion behavior:** The page CSS disables animation and transitions under `prefers-reduced-motion`; browser behavior still needs verification before cinematic acceptance.
- **Media sources and rights/provenance:** No external media or audio is approved by this brief. Use authored/owned assets or assets with recorded rights and provenance.
- **Autoplay audio:** Must remain off. Sound, if later added, begins only after an intentional visitor action.

## Navigation model

- [ ] FPS / first-person
- [ ] RPG / point-and-click
- [x] Domain-specific controls — an operations cockpit/control room fits ServerApp's actual subject; forcing FPS or RPG navigation would be cosmetic and misleading.
- [ ] Static / guided authoring journey

### Shared interaction checks

- [x] Status/evidence panels and source/provenance links render; automated checks validate their destinations.
- [x] Opening dialog keyboard focus loops, Escape dismissal, and focus restoration are browser-verified; visible-focus styling still needs owner review.
- [x] Short-desktop (1365×720) and narrow-mobile (390×844) layouts are checked for horizontal overflow.
- [ ] Touch-specific interaction behavior has not been tested.
- [ ] Browser zoom and wide/short zoomed layouts remain open.
- [x] Reduced-motion users receive a static introduction; browser behavior is verified.
- [x] The page and manifest explicitly distinguish static/illustrative content from live ServerApp hosting and telemetry.
- [x] Skip/Replay controls work under automated browser interaction.

## Technical truth and evidence

| Claim shown to visitor | Classification | Implementation location | Test / source evidence | Last verified SHA |
|---|---|---|---|---|
| Manifest validation and local provisioning | Source-implemented / CI-verified bounded slice | `src/ServerApp.Core`, `src/ServerApp.Cli`, `docs/SERVER_ROLE_MANIFEST.md` | [ServerApp CI #895](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47726508542) passed at exact development revision `f5ebda00c171669a4a861a1619276014e43637af` | `f5ebda00c171669a4a861a1619276014e43637af` |
| Dependency planning and first-fit host-capacity calculation | Source-implemented / CI-verified in-memory proof | `ProvisioningPlanBuilder`, `HostPlacementPlanner`, Core contract checks | [ServerApp CI #898](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47726661672) | `f5ebda00c171669a4a861a1619276014e43637af` |
| Execution → FSM_COS → role-adapter workflow | Source-implemented / CI-verified in-process fixture | `src/ServerApp.ExecutionHost/ExecutionComposedProvisioningHost.cs`, `docs/EXECUTION_INTEGRATION.md` | [ServerApp CI #816](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47688417872) | `f5ebda00c171669a4a861a1619276014e43637af` |
| Graceful role drain/stop, health, and bounded hosted work | Source-implemented / CI-verified bounded in-process lifecycle | `src/ServerApp.ExecutionHost/ServerRoleLifecycle.cs`, `ServerRoleHostedComponents.cs`, `ServerRoleHostedWorkAdmission.cs`, `ExecutionComposedProvisioningHost.cs` | Lifecycle contract expansion [#868](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47694363637) covers role identity, duplicate admission, explicit readiness, bounded drain/stop, retry-safe cleanup, and cross-role lifecycle rejection. Host-queryable health, five-second cooperative health deadline, bounded work admission, capacity rejection, admission closure, in-flight drain, retry after timeout, and host-queryable work snapshots passed exact-head CI [#977](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47946929304) on `2342212c75b55c023c9433192fc28e4348ab78c0`; the current documentation/design checkpoint at `64140d07b38e8313db5312191bacb59e3473845d` passed exact-head CI [#985](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47966376990). The composed host can read admission-open, in-flight, accepted, and rejected counters without changing gate or lifecycle state; stopped/inactive components no longer expose an active snapshot. The optional work component contract requires leases to be released; a timed-out drain keeps admission closed. Neither health nor work timeout can terminate an uncooperative in-process component. Readiness, health, workflow outcome, and lifecycle remain separate signals. This is not process supervision or distributed recovery. | `6afbe3550270e0fc3da42c4c25eaab6cc99e6edd` |
| Durable bot-build registry and hosted role | Source-implemented / CI-verified | `src/ServerApp.FileStore`, `src/ServerApp.DataWarehouse/BotBuildRegistryRoleComponent.cs`, `DurableBotBuildRegistry.cs` | Exact-head [ServerApp CI #1024](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/47999770981) builds the optional integration and verifies bounded work, health, drain/stop, and registry recovery after component restart | `4b45e206d782d15e1c33279d314a7c724884f54a` |
| Durable Profiles external-identity binding store | Source-implemented / CI-verified host persistence adapter | `src/ServerApp.FileStore/FileProfileExternalIdentityBindingStore.cs`, `docs/EXTERNAL_IDENTITY_BINDING_STORE.md`, Profiles source pin | Latest exact-head CI [#1257](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49148027852) reruns the FileStore suite, including restart recovery, tombstones, competing store-instance uniqueness, issuer scoping, hash-chain tampering, and incomplete-tail rejection. Authentication and authorization remain host-owned; journal is plaintext/unkeyed with no compaction/retention. | `ab23b63f5fde32d5f4b83a556dabe2e65f9783c4` |
| Durable execution-observation journal and ordered host delivery | Source-implemented / CI-verified opt-in adapter and per-run delivery contract | `src/ServerApp.FileStore/FileServerRoleExecutionObserver.cs`, `src/ServerApp.ExecutionHost/ExecutionComposedProvisioningHost.cs`, `src/ServerApp.ExecutionHost/ServerRoleExecutionObservation.cs` | Exact-head ServerApp CI [run 49221343012](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49221343012) passes the full suite, including a deterministic concurrency test proving sequence allocation and synchronous callback delivery remain ordered per run. The bounded JSONL adapter verifies disposal/reopen durability and incomplete-tail repair; queue overflow is counted and the observer must be explicitly injected. Callbacks remain synchronous and must be fast/non-blocking. | `2a06e107482d1bc640054291e8a71c72b172420c` |
| Domain-neutral aggregate/event persistence | Design exploration only; not implemented | `docs/DOMAIN_AGGREGATE_STORE_DESIGN.md`, issue #26 | City contract validation separates host authentication/authorization and domain validation from opaque durable storage. Open semantics include immutable audit envelope, idempotency recovery, event-ID deduplication, snapshot ownership, cursor retention/compaction, ambiguous commit resolution, and authorization on reads. No generic store or shared-world persistence is implemented. Exact-head CI #985 passed on documentation/design revision `64140d07b38e8313db5312191bacb59e3473845d`. | `64140d07b38e8313db5312191bacb59e3473845d` |
| Fleet placement map and workload sliders | Simulated / illustrative | Current Fleet Lab Pages artifact | Browser simulation; no real host connection or provisioning | Not a live runtime revision |
| Operations Control Room scene and opening sequence | Source-implemented static 2D instrument on development; artifact provenance and automated Chromium acceptance passed; public deployment not established | `site/operations/index.html`, `site/operations/experience.manifest.json`, Fleet Lab and Competitive Ladder cross-links; PR #28 remains a draft donor, not a merged source of truth | Pages artifact [run 49222855782](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49222855782) passed manifest/provenance validation, Jazz Hands stamping, Chromium acceptance, and static upload (artifact `16720964637`, 29,308 bytes). The page is an evidence-first 2D control-room snapshot, not a live console and not completion of StoryBuilder's spatial 3D-first target. Its current silent five-beat opening includes Skip/Replay and a reduced-motion static summary. Deployment was skipped; browser zoom, touch-specific checks, and owner visual review remain open. | `development` current scene; artifact source revision recorded in `build.json` |
| Live fleet topology, remote host health, authenticated operations, distributed routing | Planned / unverified | No production host/listener currently established | No live operational evidence | None |

Keep these separate:

- **Live:** executes in the current experience and is supported by source/test evidence.
- **Simulated:** behavior is generated by a simplified model rather than the production subsystem.
- **Illustrative:** visual or narrative representation; no operational claim.
- **Planned:** intended future behavior, not currently available.

## Visual and audio ownership

- **Visualization source / owner:** Visualize owns visualization capabilities; no integration is claimed by the current static Operations Control Room.
- **Rendering source / owner:** Renderer owns rendering representations and behavior; the Pages scene is not a Renderer integration proof.
- **Audio or score source / owner:** No audio integration is claimed.
- **Asset provenance and approval:** Must be recorded for every external or generated asset before use.
- **Fallback when an optional provider is unavailable:** The scene must remain understandable and operable without audio or remote media.
- **Unverified integrations that must not be implied:** Live ServerApp telemetry, remote host control, FSM_REST listener, configured production identity provider, production HTTPS ingress, real JWT/IdP network acceptance, independent provider-job/artifact verification, human approval, Execution task transition, Renderer, Visualize, and live multi-host scheduling. The authenticated CiAi notice-receipt boundary is source-implemented and CI-verified, but receipts remain pending independent verification.

## Status and visitor handoff

- **Latest verified baseline:** ServerApp source revision `4087c30deb83438d5a7bd02ff39865a0b319f3b7` passed exact-head CI [#1293](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49150188788), including the executable host build and all twelve CiAi notice/host-configuration contract checks.
- **Pages artifact / workflow evidence:** Operations Control Room Pages [#91](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49179849756) passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload for that development revision. The deployment job was skipped; this is not a public deployment or a running ServerApp process.
- **Shared StoryBuilder coordination:** ServerApp's roster row was refreshed in StoryBuilder commit [f6db65ec](https://github.com/TrentBest/StoryBuilder/commit/f6db65ec1d56564e3b7a484cc7437c154039c158), recording the loopback host, CI #1293, and thirteen-card/seventeen-gate Operations Control Room. StoryBuilder validation [#2224](https://github.com/TrentBest/StoryBuilder/actions/runs/49150628887) and Pages artifact [#959](https://github.com/TrentBest/StoryBuilder/actions/runs/49150628977) passed; the Pages deploy job was skipped. No public deployment was requested.
- **Branch policy:** ServerApp Sith Policy [#1132](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49179794405) failed closed because seven refs remain instead of exactly `development` + `master`. The five noncanonical refs are preserved for owner-led selective reconciliation; branch deletion is not authorized.
- **ADP integration gap:** The Profiles mapping store, separate human/producer OIDC host schemes, human ProfileId resolver, producer authenticator, dispatch/run-bound CiAi notice receiver, and producer-only HTTP route mapping are source-implemented and CI-verified at [#1257](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49148027852). The new ServerApp.Host executable composes these services with durable JSONL journals and a loopback-only listener; CI [#1293](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49150188788) passed its build and host configuration contracts. The in-memory TestServer middleware contract passed all eleven CiAi notice checks in [CI #1276](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49149613630), using deterministic test authentication rather than a production IdP. The receiver persists a notice only as `pending-independent-verification`; it does not fetch provider jobs or artifact bytes, validate artifact digest against downloaded content, accept workflow evidence, request human approval, or transition an Execution task. No public HTTP endpoint/listener or configured production IdP exists. PR #24 and the OIDC donor remain diverged selective donors; do not merge wholesale. Current CI pins FSM_Execution, Profiles, and CiAi explicitly. See [CiAi Host Integration Boundary](CIAI_HOST_INTEGRATION.md).
- **Known limitations:** No production listener, authenticated remote operations endpoint, live provider notice receipt, production identity exchange, live fleet telemetry, OS process supervision, distributed broker/scheduler, or active-role restart recovery is established.
- **Next meaningful action for the visitor:** Inspect the deterministic Fleet Lab, then inspect source, tests, and the domain charter to distinguish implemented host contracts from future operational capabilities.
- **Related repository handoffs:** FSM_COS composes; FSM_Execution owns workflow execution and task lifecycle; CiAi owns evidence production and ADP orchestration; Profiles owns profile identity; HeadlessAi provides model invocation; ServerApp must enforce host-side admission, evidence validation, persistence, and human approval; StoryBuilder coordinates visitor continuity. These are ownership relationships, not all proven live runtime integrations.

## Acceptance record

- [x] Opening explains ServerApp's actual host-operations purpose.
- [x] Skip and Replay controls are implemented and browser-verified.
- [x] Essential meaning survives sound-off and reduced-motion settings; no audio is required and reduced-motion uses a static introduction.
- [x] Domain-specific Operations Control Room navigation is clear before required interaction.
- [x] Tested controls behave as described; unverified touch/zoom behavior remains explicitly open.
- [x] Status and source/provenance evidence are visible and destination-checked.
- [x] Eight topology stations, thirteen status cards, and seventeen evidence gates render and pass browser acceptance.
- [x] Static, illustrative, simulated, planned, and live-host claims are distinguished.
- [ ] Canonical return-to-Workshop front-door URL is still unconfirmed.
- [x] Owning repository build and contract tests pass at the latest verified development revision (CI #1257).
- [x] Short-desktop and narrow-mobile overflow checks pass; reduced-motion and keyboard focus behavior pass.
- [ ] Browser zoom and touch-specific interaction review remain open.
- [ ] Owner visual review and approval remain pending.

**Reviewed by repository owner:** Pending  
**Review date (UTC):** Pending  
**Verified source baseline:** `4087c30deb83438d5a7bd02ff39865a0b319f3b7`; exact-head CI #1293 passed. Pages #90 passed manifest validation, Jazz Hands stamping, Chromium browser acceptance, and static upload with thirteen status cards and seventeen evidence gates; deployment was skipped. Subsequent absolute identity-journal path hardening is on `development` and awaits exact-head CI.  
**Outstanding decisions:** Confirm the canonical Workshop front-door URL; approve the cinematic premise and whether the control-room scene should be the primary entry; complete browser zoom/touch and owner visual review; decide when the static Operations candidate is ready for owner-authorized publication.


## Supervision follow-up — current boundary

The optional `IServerRoleHostedComponentLifetime` task is captured once and can be queried for Running, unexpected normal exit, unexpected fault/cancellation, or Stopped. That is a bounded in-process observation only. It does not proactively notify an operator, persist a completion event, restart a role, reconcile an active role after process restart, or supervise an operating-system process.

The next implementation slice is a host-owned completion notification contract with explicit observer-failure isolation and deterministic concurrency tests. Expected stop must remain distinguishable from unexpected natural completion. Notification must not mutate readiness, workflow outcome, or lifecycle state. Automatic restart is explicitly out of scope until a separate policy defines retry limits, idempotency, resource reacquisition, and operator authority. Resource-specific drain/stop failure injection remains required before claiming stronger supervision.

For the Operations Control Room, present this as a known supervision frontier rather than a green/live capability. The static page may explain the distinction, but it must not imply a running event feed.
