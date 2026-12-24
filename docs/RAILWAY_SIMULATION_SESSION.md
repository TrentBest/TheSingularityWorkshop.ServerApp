# Railway simulation session boundary

**Status:** development implementation; Physics-backed session coordinator and JSONL journal contracts are under CI verification. No public railway service or browser transport is claimed.

## Ownership

- **Physics** owns longitudinal HO electric locomotive dynamics through `HoElectricTrainStepper`.
- **ServerApp.Railway** owns the host-side adapter boundary, session command admission, fixed-step orchestration, and evidence envelope.
- **Experiences** owns the model railway, layout/route identity, and presentation mapping.
- **Renderer / Visualize** owns visual presentation; it must not become a second train-motion authority.
- **StoryBuilder** owns authored journey beats and continuity, not simulation truth.
- **Hermit** may observe versioned evidence and propose creator-facing interpretations; it does not directly mutate the simulation or approve commands.

## Implemented slice

The development source includes:

- `RailwayScenarioIdentity`, which pins experience, layout, route, consist, locomotive, and parameter-set identities/revisions.
- `RailwayControllerIntent`, which carries throttle, brake force, direction, sequence, session identity, and idempotency key only. It contains no client-authored position, distance, speed, or elapsed time.
- `RailwayCommandAdmission`, which rejects wrong-session, invalid, conflicting, and out-of-order commands and recognizes exact retries.
- `HoElectricTrainPhysicsAdapter`, which invokes the pinned `HoElectricTrainStepper` source and produces a SHA-256-bound observation envelope. Its source pin is `08e038d39de93a66b4dee4d9ac15cab4755383f7`.
- `RailwaySimulationSession`, which owns the current Physics state, advances exactly one configured fixed timestep for each newly accepted command, checks monotonic step/time progression, and returns the original observation for an exact retry without advancing twice. Ambiguous Physics failures fault the in-memory session closed.
- `RailwaySessionJournal`, a single-writer write-through JSONL journal for accepted commands and observations. It repairs only an incomplete final line and rejects complete malformed records, duplicate command keys, changed scenario identity, and non-monotonic observation steps.

The session coordinator and journal are currently separate primitives. The coordinator does **not yet append to or recover from the journal**. The journal records command and observation envelopes but not the complete Physics integrator state; crash recovery must replay accepted commands from a pinned initial state through the same Physics source and verify recovered observation digests before a session can resume. A command accepted just before interruption must not be silently dropped or applied twice.

## Physics maturity and limits

The current sample locomotive profile is explicitly **Illustrative** and states that it is not manufacturer-calibrated or measured. The source solver models a reduced-order longitudinal degree of freedom and equivalent driven-wheel set. It includes electrical current/power, motor and wheel torque, adhesion-limited traction, rolling/grade resistance, braking, wheel surface speed, and slip in its full step observation. The ServerApp envelope digest binds that full source observation, while the current public envelope exposes a smaller summary (step/time, signed route distance and velocity, energy, parameter provenance/maturity, source revision, digest, and audience).

Signed distance and velocity are intentional: reverse travel is represented with negative route coordinate and velocity. Direction remains a separate controller command. The fixed timestep is bounded by the Physics solver at 0.25 seconds maximum. The current host coordinator receives the observation audience from its trusted caller; a future authenticated host adapter must derive that audience from verified identity/role, never from browser payload.

This is a first longitudinal model, not yet full wheel/rail contact geometry, coupler dynamics, track-spline snapping, turnout routing, electrical district topology, or manufacturer-calibrated performance.

## Not implemented

- No HTTP, WebSocket, or other remote railway command endpoint.
- No public ingress. The existing ServerApp executable remains loopback-only.
- No connection from the Experiences browser controller to this session coordinator; the browser's kinematic preview must not be described as Physics-backed.
- No journal-backed coordinator, replay/recovery, snapshotting, or durable session lifecycle yet.
- No authenticated audience assignment, host-level session creation/admission, or read-only observation delivery to Experiences/Hermit.
- No Economy settlement, shop inventory, rental agreement, timetable, freight contract, or StoryBuilder narrative side effects.

## Next proof sequence

1. Bind `RailwaySimulationSession` to `RailwaySessionJournal`: append command intent before acknowledgement, append observation after a Physics step, replay from a pinned initial state, and verify exact digests.
2. Add a host-owned session registry with immutable scenario pinning and identity-derived audience.
3. Add deterministic contract checks for crash windows, replay, duplicate/out-of-order commands, and changed payload under a reused idempotency key.
4. Expose a bounded authenticated host transport only after the host/session lifecycle and recovery semantics are proven. Keep the default listener loopback-only.
5. Bind Experiences to read-only host observations; keep client input limited to controller intent and keep Hermit read-only/proposal-only.

No NuGet dependency, public listener, package publication, master update, or branch cleanup is part of this slice.
