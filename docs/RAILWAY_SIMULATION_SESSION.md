# Railway simulation session boundary

**Status:** CI-verified on development commit `372393ddb341ae90dc65f675e3e4ae4ecfc44406` by exact-head ServerApp CI #1575. Deterministic restart/replay contracts pass. No registered production host session, public railway service, or browser transport is claimed.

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
- RailwaySessionJournal, a single-writer write-through JSONL journal for accepted commands and observations. It repairs only an incomplete final line and rejects complete malformed records, duplicate command keys, changed scenario identity, and non-monotonic observation steps.
- RailwaySessionStart, a versioned host-owned seed containing the exact scenario, Physics source SHA, locomotive definition and parameter maturity/provenance, consist, initial complete TrainState, supply voltage/current limits, grade, fixed timestep, and gravitational constant. RailwaySessionStartStore persists it beside the JSONL journal and refuses silent replacement.
- RailwaySessionRecovery, which rebuilds admission and the complete integrator state by replaying each ordered intent through the same pinned Physics source. It compares every regenerated observation envelope—including the digest and audience—to the journal and fails closed on missing pairs, source mismatch, identity mismatch, or divergence.

A journal and its session-start sidecar represent one railway session. The sidecar is a versioned immutable seed; the JSONL file is the ordered accepted-intent/observation history. Recovery does not trust a browser-supplied seed or a persisted client position/speed.

## Recovery semantics

1. Persist the session-start seed before admitting commands.
2. Append an accepted controller intent to the journal and cross the write-through flush barrier.
3. Advance one fixed Physics step from the current authoritative state.
4. Append the resulting source-owned observation and cross its durability barrier.
5. On restart, load and validate the immutable seed, verify the exact Physics source pin, and open/recover the journal.
6. Require complete command/observation pairs in order. Replay each command from the seed and compare the full regenerated observation envelope.
7. Return a resumable session only after every pair matches. Exact retries then return the original observation without advancing twice.

A process interruption after command append but before observation append leaves an unmatched command. Recovery deliberately fails closed; it does not silently drop or reapply that command. The journal and in-memory coordinator are still separate APIs: the contract harness composes them in the required order, but a production host-owned serialized operation must enforce append-before-acknowledgement, one Physics advance, and observation durability before exposing a resumable remote session. A torn, incomplete final JSONL line may be removed, but a complete malformed record is corruption and is rejected. A changed command under a previously used idempotency key, non-contiguous sequence, source/parameter mismatch, or replay divergence is also rejected.

## Physics maturity and limits

The current sample locomotive profile is explicitly **Illustrative** and states that it is not manufacturer-calibrated or measured. The source solver models a reduced-order longitudinal degree of freedom and equivalent driven-wheel set. It includes electrical current/power, motor and wheel torque, adhesion-limited traction, rolling/grade resistance, braking, wheel surface speed, and slip in its full step observation. The ServerApp envelope digest binds that full source observation, while the current public envelope exposes a smaller summary (step/time, signed route distance and velocity, energy, parameter provenance/maturity, source revision, digest, and audience).

Signed distance and velocity are intentional: reverse travel is represented with negative route coordinate and velocity. Direction remains a separate controller command. The fixed timestep is bounded by the Physics solver at 0.25 seconds maximum. The current session coordinator receives observation audience from its trusted caller; a future authenticated host adapter must derive that audience from verified identity/role, never from browser payload.

This is a first longitudinal model, not yet full wheel/rail contact geometry, coupler dynamics, track-spline snapping, turnout routing, electrical district topology, or manufacturer-calibrated performance.

## Not implemented

- No HTTP, WebSocket, or other remote railway command endpoint.
- No public ingress. The existing ServerApp executable remains loopback-only.
- No connection from the Experiences browser controller to this session coordinator; the browser's kinematic preview must not be described as Physics-backed.
- No authenticated audience assignment, host-level session registry/admission, or read-only observation delivery to Experiences/Hermit.
- No Economy settlement, shop inventory, rental agreement, timetable, freight contract, or StoryBuilder narrative side effects.

## Next proof sequence

1. Verify the seed/journal/replay implementation with exact-head ServerApp CI, including restart after multiple steps, reverse motion, exact retry after restart, changed-payload tampering, torn-tail recovery, complete-record corruption, and replay divergence.
2. Add a host-owned session registry with immutable scenario pinning and identity-derived audience.
3. Define authenticated reconnect/observation delivery semantics before transport implementation. Keep the existing listener loopback-only and do not wire GitHub Pages directly to an unauthenticated endpoint.
4. Bind Experiences to read-only host observations; keep client input limited to controller intent and keep Hermit read-only/proposal-only.

No NuGet dependency, public listener, package publication, master update, or branch cleanup is part of this slice.
