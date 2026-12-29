# Railway simulation session boundary

**Status:** The versioned seed, deterministic restart/replay, serialized host registry, host DI registration, owner-bound command authorization seam, and bounded read-only observation query seam are implemented on ServerApp `development`. The latest exact-head CI run [52421204657](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52421204657) passed all 32 build and contract-check steps, including the railway query and authentication contract checks. The implementation includes a bounded intent-only HTTP handler, but it is deliberately **not mapped by the running host**. Review found that the handler's original human read-scope check did not bind a caller to the owner of a specific session or require a distinct control/decision scope. The handler now requires both configured `HumanReadScope` and distinct `HumanDecideScope`, resolves the caller's Profiles identity, and compares it with the immutable session owner. The host still exposes no railway command route: endpoint contract tests for unauthenticated callers, missing scopes, wrong owners, unknown sessions, and valid owners must pass before the route is mapped. Experiences' browser player advances the Physics-owned HO stepper through .NET WebAssembly; its verified visitor artifact was deployed for Experiences commit `e71718c067d70e5d4e677044788b91388d5feec6` by Pages run [52027948505](https://github.com/TrentBest/TheSingularityWorkshop.Experiences/actions/runs/52027948505). That browser simulation remains client-side Physics-backed and is not yet connected to ServerApp-authoritative observations.

## Ownership

- **Physics** owns longitudinal HO electric locomotive dynamics through HoElectricTrainStepper.
- **ServerApp.Railway** owns the host-side adapter, immutable session-start seed, command admission, fixed-step orchestration, durable command/observation journal, and deterministic restore/replay.
- **Experiences** owns the model railway, layout/route identity, and presentation mapping.
- **Renderer / Visualize** owns visual presentation; it must not become a second train-motion authority.
- **StoryBuilder** owns authored journey beats and continuity, not simulation truth.
- **Hermit** may observe versioned evidence and propose creator-facing interpretations; it does not directly mutate the simulation or approve commands.

## Implemented source boundary

The development source includes:

- RailwayScenarioIdentity, which pins experience, layout, route, consist, locomotive, and parameter-set identities/revisions.
- RailwayControllerIntent, which carries throttle, brake force, direction, sequence, session identity, and idempotency key only. It contains no client-authored position, distance, speed, or elapsed time.
- RailwayCommandAdmission, which rejects wrong-session, invalid, conflicting, and out-of-order commands and recognizes exact retries.
- HoElectricTrainPhysicsAdapter, which invokes the pinned HoElectricTrainStepper source (08e038d39de93a66b4dee4d9ac15cab4755383f7) and produces a SHA-256-bound observation envelope.
- RailwaySimulationSession, which owns the current Physics state, advances exactly one configured fixed timestep for each newly accepted intent, checks monotonic step/time progression, and returns the original observation for an exact retry without advancing twice.
- RailwaySessionJournal, a single-writer write-through JSONL journal for accepted commands and observations. Accepted-command records persist the trusted host-derived observation audience as journal metadata (never as browser intent). It repairs only an incomplete final line and rejects complete malformed records, duplicate command keys, changed scenario identity, invalid audience metadata, and non-monotonic observation steps.
- RailwaySessionStart, a versioned host-owned seed (schema v2) containing the exact scenario, Physics source SHA, locomotive definition and parameter maturity/provenance, consist, initial complete TrainState, supply voltage/current limits, grade, fixed timestep, gravitational constant, and a required non-empty owner Profiles `ProfileId` (stored as its GUID value). RailwaySessionStartStore persists it beside the JSONL journal and refuses silent replacement. Older v1 seeds fail closed rather than silently acquiring an owner.
- RailwaySessionRecovery, which rebuilds admission and the complete integrator state by replaying each ordered intent through the same pinned Physics source. It compares every completed observation envelope—including the digest and audience—to the journal. If the journal ends with exactly one accepted command lacking its observation, it replays that command from the immutable seed using the persisted trusted audience and durably appends the regenerated observation while holding the single-writer journal. Other malformed ordering, source mismatch, identity mismatch, invalid audience, or digest divergence fails closed.
- RailwaySessionRegistry, which owns per-session serialization, keeps the single-writer journal open, flushes each accepted intent before one Physics advance, and flushes the resulting observation before acknowledging the command. It recognizes exact retries without appending duplicate records, restores sessions from the pinned seed and journal, and retries recovery if another process commits between replay and exclusive writer acquisition.
- ServerApp.Host registers the registry as a host-owned singleton and provides an absolute configurable railway session directory.
- RailwayHostEndpoints contains a bounded intent-only command handler and an owner-bound read-only observation query seam, but `Program.cs` intentionally does **not** map either route. The command handler requires both configured HumanReadScope and HumanDecideScope and compares the host-resolved Profiles ProfileId with the immutable session owner. The read query requires HumanReadScope and the same owner binding; it validates a cursor and bounded page size, reads journaled observations without advancing Physics, and uses one-record lookahead to report HasMore and the next cursor. Contract checks cover owner read success, wrong-owner denial, invalid cursor rejection, expected page/cursor values, and prove the query leaves the journal unchanged. Keeping both routes unmapped means these are tested host seams, not reachable HTTP endpoints. The command request DTO remains free of position, distance, speed, elapsed-time, scenario, audience, and profile fields.

A journal and its session-start sidecar represent one railway session. The sidecar is a versioned immutable seed; the JSONL file is the ordered accepted-intent/observation history. Recovery does not trust a browser-supplied seed or a persisted client position/speed.

## Recovery semantics

1. Persist the session-start seed before admitting commands.
2. Append an accepted controller intent to the journal and cross the write-through flush barrier.
3. Advance one fixed Physics step from the current authoritative state.
4. Append the resulting source-owned observation and cross its durability barrier.
5. On restart, load and validate the immutable seed, verify the exact Physics source pin, and open/recover the journal.
6. Replay each complete command/observation pair from the seed and compare the full regenerated observation envelope, including its digest and audience.
7. If and only if one final accepted command has no observation, replay it from the seed using the trusted audience stored in that command record, then append the regenerated observation before returning the session.
8. Return a resumable session only after the journal is fully paired and every completed observation matches. Exact retries then return the original observation without advancing twice.

A process interruption after command append but before observation append leaves one durable unmatched command. The command record now includes the audience chosen by the trusted host caller before the durability barrier; this value is journal metadata, not a browser-controlled intent field. Recovery holds the exclusive single-writer journal while replaying and completing that one final command, so it cannot race another writer between snapshot and repair. Replaying from the immutable seed reconstructs the pre-command Physics state even if the prior process advanced only in RAM before dying. A torn, incomplete final JSONL line may be removed, but a complete malformed record, multiple or unexpected unmatched records, invalid audience, changed command under a previously used idempotency key, non-contiguous sequence, source/parameter mismatch, or replay divergence is rejected.

## Physics maturity and limits

The current sample locomotive profile is explicitly **Illustrative** and states that it is not manufacturer-calibrated or measured. The source solver models a reduced-order longitudinal degree of freedom and equivalent driven-wheel set. It includes electrical current/power, motor and wheel torque, adhesion-limited traction, rolling/grade resistance, braking, wheel surface speed, and slip in its full step observation. The ServerApp envelope digest binds that full source observation, while the current public envelope exposes a smaller summary (step/time, signed route distance and velocity, energy, parameter provenance/maturity, source revision, digest, and audience).

Signed distance and velocity are intentional: reverse travel is represented with negative route coordinate and velocity. Direction remains a separate controller command. The fixed timestep is bounded by the Physics solver at 0.25 seconds maximum. The session coordinator receives observation audience from its trusted caller, and the journal persists that value alongside the accepted intent for deterministic recovery. The dormant HTTP handler assigns `Player` in server code, but is not registered in the running host. Crew/Referee audiences still require trusted role bindings.

This is a first longitudinal model, not yet full wheel/rail contact geometry, coupler dynamics, track-spline snapping, turnout routing, electrical district topology, or manufacturer-calibrated performance.

## Not implemented

- No WebSocket transport, public ingress, or external listener. The existing ServerApp executable remains loopback-only.
- No connection from the Experiences browser controller to this session coordinator. The current visitor player is a client-side .NET WebAssembly host of the Physics-owned HO stepper; it is Physics-backed but is not yet driven by ServerApp-authoritative observations.
- No session-creation API or browser-visible scenario/seed selection. A trusted host workflow must provision the immutable session-start seed.
- The command handler and read-only observation query are implemented as host-callable seams with ProfileId owner binding and their respective scope checks. The observation query's paging and non-mutation contract is tested. Neither route is mapped in the running host: full HTTP endpoint tests, including validated OIDC identity resolution, missing scopes, unknown sessions, malformed intents, exact retries/conflicts, and authenticated observation paging, are still required before mapping. Crew/Referee role bindings and role-specific audience delivery remain future work.
- No Economy settlement, shop inventory, rental agreement, timetable, freight contract, or StoryBuilder narrative side effects.

## Next proof sequence

1. Keep the registry's append-before-advance ordering, exact retry, restart restoration, and single-writer behavior covered by exact-head ServerApp CI.
2. Add host endpoint contract tests for the existing host-owned authorization path: validated OIDC issuer/subject → Profiles ProfileId, immutable session-owner comparison, both distinct read and decision scopes, unknown sessions, and malformed intents. The session-owner seed is schema v2 and rejects ownerless legacy seeds. Keep every failure closed; never accept audience, ProfileId, scenario ownership, or session seed from browser payload.
3. Complete host-level HTTP endpoint tests for both unmapped routes, including OIDC-to-ProfileId resolution, wrong-owner denial, scope combinations, unknown sessions, malformed intent, retry/conflict, observation paging, and reconnect behavior. The query seam is implemented and contract-tested, but is not yet an HTTP route.
4. Provision sessions through a trusted host workflow and verify authenticated endpoint behavior before mapping either route. Keep the host's loopback-only listener in force until a separately reviewed HTTPS ingress and deployment configuration exist.
5. Bind Experiences to read-only ServerApp observations only after the authenticated lifecycle and transport are verified; keep client input limited to controller intent and keep Hermit read-only/proposal-only.

No NuGet dependency, public listener, package publication, master update, or branch cleanup is part of this slice.
