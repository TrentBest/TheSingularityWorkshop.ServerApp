# Railway simulation session boundary

**Status:** The versioned seed, deterministic restart/replay, serialized host registry, and host DI registration are present on ServerApp `development` at `628b3c3cd00feb5ee2b681a9d6ebe945c744f5e8`; ServerApp CI run [52033969719](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52033969719) passed on that exact commit. Experiences' browser player now advances the Physics-owned HO stepper through .NET WebAssembly, and the verified visitor artifact was deployed for Experiences commit `e71718c067d70e5d4e677044788b91388d5feec6` by Pages run [52027948505](https://github.com/TrentBest/TheSingularityWorkshop.Experiences/actions/runs/52027948505). That browser simulation is client-side Physics-backed, not yet ServerApp-authoritative. No authenticated remote railway command endpoint or browser-to-ServerApp transport is claimed.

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
- RailwaySessionStart, a versioned host-owned seed containing the exact scenario, Physics source SHA, locomotive definition and parameter maturity/provenance, consist, initial complete TrainState, supply voltage/current limits, grade, fixed timestep, and gravitational constant. RailwaySessionStartStore persists it beside the JSONL journal and refuses silent replacement.
- RailwaySessionRecovery, which rebuilds admission and the complete integrator state by replaying each ordered intent through the same pinned Physics source. It compares every completed observation envelope—including the digest and audience—to the journal. If the journal ends with exactly one accepted command lacking its observation, it replays that command from the immutable seed using the persisted trusted audience and durably appends the regenerated observation while holding the single-writer journal. Other malformed ordering, source mismatch, identity mismatch, invalid audience, or digest divergence fails closed.
- RailwaySessionRegistry, which owns per-session serialization, keeps the single-writer journal open, flushes each accepted intent before one Physics advance, and flushes the resulting observation before acknowledging the command. It recognizes exact retries without appending duplicate records, restores sessions from the pinned seed and journal, and retries recovery if another process commits between replay and exclusive writer acquisition.
- ServerApp.Host registers the registry as a host-owned singleton and provides an absolute configurable railway session directory. The registry is not exposed through HTTP; audience remains a trusted host-supplied value.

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

Signed distance and velocity are intentional: reverse travel is represented with negative route coordinate and velocity. Direction remains a separate controller command. The fixed timestep is bounded by the Physics solver at 0.25 seconds maximum. The session coordinator receives observation audience from its trusted caller, and the journal persists that value alongside the accepted intent for deterministic recovery. A future authenticated host adapter must derive it from verified identity/role, never from browser payload.

This is a first longitudinal model, not yet full wheel/rail contact geometry, coupler dynamics, track-spline snapping, turnout routing, electrical district topology, or manufacturer-calibrated performance.

## Not implemented

- No HTTP, WebSocket, or other remote railway command endpoint.
- No public ingress. The existing ServerApp executable remains loopback-only.
- No connection from the Experiences browser controller to this session coordinator. The current visitor player is a client-side .NET WebAssembly host of the Physics-owned HO stepper; it is Physics-backed but is not yet driven by ServerApp-authoritative observations.
- No authenticated audience resolver, remote session admission endpoint, or read-only observation delivery to Experiences/Hermit. The registry currently accepts an audience only from a trusted host caller; it is not derived from an HTTP principal yet.
- No Economy settlement, shop inventory, rental agreement, timetable, freight contract, or StoryBuilder narrative side effects.

## Next proof sequence

1. Keep the registry's append-before-advance ordering, exact retry, restart restoration, and single-writer behavior covered by exact-head ServerApp CI.
2. Add an authenticated railway principal resolver that derives Player/Crew/Referee audience from the validated OIDC identity and host-owned role bindings; never accept audience, ProfileId, scenario ownership, or session seed from browser payload.
3. Add scenario/session authorization and a bounded read-only observation contract before exposing command admission. The host's loopback-only listener remains in force until a separately reviewed HTTPS ingress and deployment configuration exist.
4. Define reconnect, sequence-gap, retry, and observation-cursor semantics; then add the authenticated host endpoint and contract tests.
5. Bind Experiences to read-only ServerApp observations; keep client input limited to controller intent and keep Hermit read-only/proposal-only.

No NuGet dependency, public listener, package publication, master update, or branch cleanup is part of this slice.
