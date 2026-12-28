# Domain-Neutral Aggregate Store — Design and Implementation

**Status:** Core contract, process-local adapter, and generic file-backed journal implemented; production shared-world integration remains unimplemented  
**Owner:** ServerApp owns host-side persistence orchestration and storage policy. Each domain owns its aggregate identity, event vocabulary, validation, and state projection.  
**Related:** [ServerApp issue #26](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/26)

## 1. Decision to preserve

ServerApp needs a reusable persistence boundary for domain hosts, but it must not turn ServerApp into the owner of every domain's data model.

The existing `IBotBuildRegistryStore` is a useful durability reference: expected-revision compare-and-swap, durable acknowledgement, append-only journal frames, checksums, torn-tail recovery, schema versioning, and cross-process locking. It is deliberately specific to bot-build registrations. Do not rename or stretch it into a generic database abstraction.

The existing `FileBotBuildRegistryStore` is likewise a proven bot-build registry store, not yet a general aggregate/event store. Its file format and recovery policy should inform a separate implementation, not leak into the domain-neutral contract.

## 2. Ownership boundaries

| Concern | Owner |
|---|---|
| Aggregate identity, invariants, event meaning, event schema, reducer/projection | Domain repository |
| Authenticated principal, tenant/domain scope, authorization decision, policy | Hosting application / ServerApp host |
| Durable append, revision compare-and-swap, idempotency enforcement, replay, snapshots, cursor retention | ServerApp persistence adapter |
| Hot read models and query projections | Domain or DataWarehouse consumer; rebuildable from durable history |
| Network replication, cross-region consistency, conflict resolution | Explicit future capability; not implied by this contract |

A storage adapter must never infer authorization from an aggregate ID, tenant string, client claim, or event payload. The host authorizes before calling the store and passes only the already-authorized scope.

## 3. Proposed minimum vocabulary

- **Aggregate key:** stable, opaque tuple `(scope, aggregateType, aggregateId)`. Scope is supplied by the trusted host, not accepted as proof of authorization.
- **Revision:** monotonically increasing per aggregate, starting at zero for an absent aggregate. A successful append advances it exactly once.
- **Event envelope:** immutable event ID, aggregate key, aggregate revision, schema identifier/version, occurrence timestamp, and opaque domain payload bytes.
- **Idempotency key:** stable caller-generated operation identity scoped to the aggregate. Repeating the same key and same canonical request returns the original committed outcome; reusing it for different content fails closed.
- **Expected revision:** compare-and-swap precondition supplied by the domain/host. A mismatch produces a conflict and no append.
- **Durable acknowledgement:** success is returned only after the adapter's documented durability barrier. An adapter must not report failure after the append is known to have committed.
- **Change cursor:** opaque, adapter-issued continuation token for bounded history reads. It is not an authorization token and must be bound to the requested scope by the host.

## 4. Candidate API shape

This is a discussion shape, not a committed public API. Exact names, payload representation, and cancellation semantics require review before implementation.

```csharp
public sealed record AggregateKey(
    string Scope,
    string AggregateType,
    string AggregateId);

public sealed record AggregateEvent(
    string EventId,
    string SchemaId,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    ReadOnlyMemory<byte> Payload);

public sealed record AggregateSnapshot(
    AggregateKey Key,
    long Revision,
    int SnapshotSchemaVersion,
    ReadOnlyMemory<byte> State);

public enum AggregateAppendStatus
{
    Committed,
    RevisionConflict,
    IdempotencyConflict
}

public sealed record AggregateAppendResult(
    AggregateAppendStatus Status,
    long CurrentRevision,
    string? CommitId);

public interface IDurableAggregateStore
{
    ValueTask<AggregateSnapshot?> LoadAsync(
        AggregateKey key,
        CancellationToken cancellationToken = default);

    ValueTask<AggregateAppendResult> AppendAsync(
        AggregateKey key,
        long expectedRevision,
        string idempotencyKey,
        IReadOnlyList<AggregateEvent> events,
        CancellationToken cancellationToken = default);

    ValueTask<AggregateHistoryPage> ReadHistoryAsync(
        AggregateKey key,
        string? cursor,
        int pageSize,
        CancellationToken cancellationToken = default);
}
```

The shape intentionally omits a generic `SaveAsync(state)`: replacing arbitrary state without expected revision and event history would erase the concurrency and audit guarantees this abstraction is meant to provide.

A production contract will need a precise answer for atomic multi-event batches, empty batches, duplicate event IDs, idempotency-key retention, unknown schema versions, cursor expiry, and whether snapshots are materialized by the adapter or by a domain projector.

## 5. Required semantics before implementation

1. **Atomic append:** one call commits all events or none. Event revisions are contiguous and deterministic.
2. **Optimistic concurrency:** append succeeds only when the aggregate's current revision equals `expectedRevision`.
3. **Idempotency:** a retry after an ambiguous network/process outcome can recover the original commit result without duplicating events.
4. **Durable acknowledgement:** specify the exact flush/transaction barrier per adapter. Cancellation before the barrier may abort; after the barrier it must not turn a committed write into a reported failure.
5. **Replay:** history is ordered by aggregate revision. A checkpoint is only an optimization; it cannot change event meaning or skip validation of later records.
6. **Schema evolution:** each event and snapshot carries explicit schema identity/version. Supported older versions migrate deterministically; unknown major versions fail closed.
7. **Corruption handling:** distinguish a torn final append from a complete malformed record. Only the former may be repaired automatically, under a documented recovery rule.
8. **Concurrency:** independent processes must not append stale revisions or interleave records. Lock/transaction behavior and timeout outcomes are testable.
9. **Bounded reads:** page sizes and payload/frame sizes are bounded. Cursors are opaque and resumable within their documented retention window.
10. **Failure clarity:** storage unavailable, lock timeout, revision conflict, idempotency conflict, unsupported schema, corruption, and cancellation are distinct outcomes.

## 6. Security and tenancy

- Authorization is performed by the host before store access; storage is not an authorization engine.
- The host derives scope from authenticated context and an approved domain binding. A request body cannot choose a privileged scope.
- Every lookup, append, and history read is keyed by the complete aggregate key; no fallback to another scope or aggregate is permitted.
- Event payloads are opaque to the store. The store must not deserialize arbitrary CLR types or load assemblies based on payload content.
- Encryption at rest, key rotation, retention, erasure/legal hold, and backup policy are adapter/deployment decisions that must be explicit before sensitive production data is stored.

## 7. Implementation sequence

1. Review this contract against City persistence requirements and the existing file-store implementation; settle aggregate key and event-envelope semantics.
2. Add Core contracts and deterministic in-memory contract adapter only after the semantics are accepted.
3. Add contract tests for revision conflicts, idempotent retry, multi-event atomicity, ordered replay, schema rejection/migration, bounded cursors, and concurrent writers.
4. Implement a separate file-backed adapter only after process-level lock, crash, torn-tail, and recovery tests are in place. Reuse proven low-level patterns without inheriting bot-build-specific framing.
5. Add a domain-owned sample aggregate and reducer in a separate integration/test assembly. ServerApp must not invent City events or own City state transitions.
6. Evaluate DataWarehouse as a rebuildable projection, not the durable source of truth.
7. Consider replication or multi-host consistency only as a separate design with explicit guarantees and failure modes.

## 8. Evidence boundary

At this stage, ServerApp has a durable file-backed bot-build registry with revision checks, journal/checkpoint recovery, and file-store contract tests. This document proposes a separate general aggregate boundary; it does **not** claim that ServerApp currently provides general aggregate persistence, event sourcing for arbitrary domains, shared-world saves, multi-process proof for every scenario, replication, or production storage operations.


## 9. City contract validation — 2026-12-08

Reviewed against SingularityCity `development` revision `ea93455688ca7ab2ddc3cf65ccafc23824e28fcf`, especially `docs/PERSISTENCE_AND_WORLD_CONTINUITY.md`, `assets/js/city-notebook.mjs`, `schemas/visitor-notebook.schema.json`, and `tests/city-notebook-contract.test.mjs`.

### What the City contract confirms

The proposed boundary is directionally correct: City owns spatial identity and domain invariants; the trusted host owns authenticated sessions, authorization enforcement, durable commit, concurrency, recovery, and replication; projections remain rebuildable. City explicitly separates:
- version-controlled world definitions;
- visitor-local notebook continuity (browser localStorage, versioned, bounded, exportable);
- shared authoritative world state (not implemented);
- derived presentation state.

The notebook is intentionally not a host persistence example. Its browser-local revision counter, notes, and visit history are not authoritative aggregate revisions, authenticated identity, or shared state. The host contract must not absorb or reinterpret that local schema.

### Required refinement before a public contract

The initial candidate API is too small to represent the full host/domain seam on its own. Preserve the store as a low-level durable aggregate/event primitive, and define a separate host-facing command boundary above it. The responsibilities should be explicit:

| Concern | Host command boundary | Durable store |
|---|---|---|
| Authenticated principal and session | Resolve and authenticate; reject missing/expired identity | Persist only the trusted actor reference required by the audit contract |
| Scope and authorization | Derive scope from trusted session and authorize every command/read | Treat scope as an opaque key; never authorize |
| Domain validation | Invoke the owning domain's validator/invariant policy before append | Treat payload as opaque bytes; enforce framing and store invariants only |
| Revision and idempotency | Require expected revision and stable command identity | Enforce atomic CAS and idempotent commit outcome |
| Event audit envelope | Bind host timestamp, actor, correlation, provenance and validated event identity | Persist immutable envelope fields and payload atomically |
| Cross-domain work | Coordinate explicit workflow/saga and compensation | Guarantee atomicity only within one aggregate append/batch |
| Projections and observers | Publish only after durable commit; rebuild/reconcile by cursor | Provide ordered history and documented cursor/snapshot semantics |

### Envelope and operation decisions

Before implementing Core interfaces, revise the candidate event envelope to carry (or unambiguously bind) event type, aggregate revision, host-assigned occurrence time, trusted actor reference, correlation/causation reference, schema identity/version, provenance/dependency revisions, and opaque canonical payload. The aggregate key carries the host-derived scope. Client claims must never populate trusted actor, scope, timestamp, or revision fields directly.

Keep the store API free of City nouns such as parcel, building, district, mayor, zoning, or resident. A City adapter/domain layer maps its own commands and invariants into the generic envelope. Physics terrain revisions, Economy ledger references, and Experience state remain foreign references, not nested mutable records.

The contract still needs normative answers for:
- whether one append contains exactly one aggregate revision even when it carries multiple events;
- how a duplicate idempotency key returns the original commit result, and how key reuse with different canonical request bytes fails;
- how duplicate event IDs are handled independently of command idempotency;
- whether a snapshot is a store primitive or a domain projector artifact, and how its covered revision is verified;
- cursor scope binding, expiry/retention, ordering, and behavior after compaction;
- storage failure versus ambiguous commit outcomes, including how callers query an idempotency key after a lost response;
- host authorization on every history/snapshot read, not just writes.

### Reusable evidence and gaps

The current `FileBotBuildRegistryStore` already demonstrates a bounded append journal, expected-revision compare-and-swap, checksummed frames, checkpoint compaction, durable flush, torn-final-frame repair, malformed-frame rejection, and an exclusive sidecar lock. Issue #27 records separate-process tests for competing transitions, process termination while holding the lock, replay after durable append, and bounded lock timeout on the Ubuntu runner's local filesystem.

That evidence is a pattern inventory, not a reusable general store implementation. The current store's replacement-snapshot contract and bot-build-specific serialization do not supply event identity, idempotency, multi-event semantics, generic snapshots, resumable cursors, schema migration, host authorization, or network-filesystem guarantees. Do not copy its framing wholesale or relabel it as a general store.

### Decision

**Proceed with design validation only. Do not add Core contracts or an adapter yet.** The City document establishes a useful target, but the envelope, command/store split, idempotency recovery, cursor retention, snapshot ownership, and failure model must be settled first. The City Notebook remains local-only; shared authoritative world state remains unimplemented. The next implementation gate is a reviewed contract and deterministic in-memory adapter with contract tests, followed by a separate file adapter only after those semantics are stable.

## 10. Normative contract decisions — 2026-12-26

The following decisions close the design questions required for the first Core contract and deterministic in-memory adapter. They are normative for that implementation slice; they do not claim durability or production readiness.

### 10.1 Command and event atomicity

- One accepted append command advances exactly one aggregate revision, regardless of the number of events in its batch.
- Every event in that batch carries the same resulting aggregate revision and a zero-based ordinal preserving caller order.
- Empty batches are invalid. A batch is all-or-nothing; no event from a rejected batch is visible.
- The expected revision is the current revision at command admission. An absent aggregate has revision zero.

### 10.2 Idempotency and event identity

- A command idempotency key is scoped by the complete aggregate key: scope, aggregate type, and aggregate ID.
- The canonical request fingerprint binds the complete aggregate key, expected revision, ordered event IDs, event types, schema IDs and versions, host-stamped occurrence times, actor references, correlation and causation references, provenance/dependency revisions, and exact canonical payload bytes. The store compares the canonical request, not a caller-provided hash.
- All immutable host-stamped envelope fields are part of the fingerprint. A retry must reuse the original envelope; it cannot silently acquire a new timestamp, actor, correlation, or provenance.
- **Receipt lookup precedes expected-revision validation.** After the host has authorized the operation and the store has validated the aggregate key/idempotency key/request shape, an existing receipt is checked first. An identical canonical request returns the original receipt even if later commands advanced the aggregate. Reuse of that key with different canonical content returns idempotency conflict. Only an unseen key is evaluated against expected revision.
- Event IDs are unique within the complete aggregate key for the retained history epoch. Reusing an event ID under a different command key is rejected; an exact retry of its original command is resolved by the idempotency receipt first. Event-ID reuse after history compaction is not silently permitted: a new retention epoch must have an explicit policy before compaction is implemented.
- The receipt identifies the aggregate key, committed revision, commit identity, ordered event IDs, and whether this response is the original commit or a replayed receipt. Replay does not alter the original receipt's durable meaning.

### 10.3 Commit uncertainty and read consistency

- A successful append is immediately observable to subsequent reads through the same adapter contract.
- A durable adapter must atomically persist the command receipt with the event batch. A retry after a lost response returns that receipt.
- If an adapter cannot determine whether the durability barrier was crossed, it reports outcome-unknown. The caller resolves uncertainty by querying/retrying with the same aggregate key and idempotency key and the exact same canonical request; it must not mint a replacement key.
- Cancellation is only a cancellation-before-commit result when the adapter can prove no commit occurred. Once committed, cancellation cannot be surfaced as if the command had failed.

### 10.4 Snapshot and history cursor semantics

- Snapshots are opaque domain-projector checkpoints. The store does not deserialize domain state or create domain snapshots. A persisted checkpoint is bound to the complete aggregate key, exact covered revision, schema identity/version, and checksum. Event history remains the audit/recovery source.
- History cursors are opaque, bounded continuation handles scoped to the complete aggregate key and a retention epoch. Page size and cursor lifetime are bounded by adapter policy.
- A cursor whose retention epoch has expired or whose continuation point was compacted returns an explicit cursor-expired/retention-gap outcome. It never silently resumes from the latest event.
- Cursor issuance, expiry, and compaction are not implemented by the first in-memory adapter unless its tests can exercise those semantics deterministically. The public contract must still make expiry explicit rather than treating a cursor as an arbitrary offset.

### 10.5 Authorization boundary and failures

- The host authenticates and authorizes every load, snapshot, append, idempotency lookup, and history read before invoking the store. The store is not an authorization engine; scope is an opaque key, not proof.
- Trusted actor, timestamp, correlation/causation, and provenance metadata are assigned by the host/domain adapter and persisted immutably. Client payloads cannot choose or override them.
- Failure outcomes remain distinguishable: invalid request, revision conflict, idempotency conflict, duplicate event ID, unsupported schema, corruption, unavailable/lock timeout, cursor expiry/retention gap, cancellation-before-commit, and outcome-unknown.
- Storage payloads remain opaque canonical bytes. ServerApp does not define City, Bunnies, Economy, or Experiences event vocabularies and does not own their reducers.

### 10.6 First implementation gate

The next implementation slice is deliberately limited to:
1. Core value/contracts for aggregate identity, immutable event envelopes, append commands, receipts, and explicit outcomes.
2. A deterministic in-memory adapter with atomic batch append, per-aggregate revision CAS, receipt-before-CAS retry handling, retained-history event-ID uniqueness, and ordered reads.
3. Shared executable contract checks for empty/atomic batches, contiguous single-revision batch semantics, stale CAS, exact retry after later revisions, changed-request idempotency conflict, event-ID reuse, concurrent writers, and read-after-append ordering.
4. An explicit host-facing authorization seam tested independently so unauthorized callers cannot reach the store.

History cursor expiry, snapshot checkpoint validation, crash recovery, file locking, durable outcome-unknown resolution, file-backed storage, City integration, Bunnies multi-visitor integration, and network replication remain later gates. The in-memory adapter proves semantics only; it is not persistent across process restarts and must never be registered as production shared-world storage.


## 11. Implementation checkpoint — 2026-12-27

The first implementation slice is now present on `development` and exact-head CI verified:

- `src/ServerApp.Core/AggregateStoreContracts.cs` defines aggregate identity, immutable event drafts, append commands, event records/read results, commit receipts/outcomes, `IAggregateStore`, and the host-facing `AuthorizedAggregateStore` wrapper.
- `src/ServerApp.Core/InMemoryAggregateStore.cs` provides a process-local in-memory adapter for the Core contract. It is not registered in `ServerApp.Host` or any production composition; it is a semantics/test adapter, not durable shared-world authority.
- The checks cover empty-batch rejection; atomic multi-event append at one aggregate revision with stable ordinals; stale compare-and-swap; exact idempotent receipt recovery before CAS even after later revisions; changed-request and changed-host-metadata conflicts; event-ID uniqueness; 24 concurrent writers; read-after-append; and authorization denial before storage access for reads, history reads, and appends.
- Contract and test foundation commits: `5c47f60b5740d40f2acd2cc6f43b50401d601247`, `8cfc69a24c0249c01122b7efae54318cf6381681`, and `628b3c3cd00feb5ee2b681a9d6ebe945c744f5e8`. The reusable process-local adapter was added in `65caf2dfd70d139cc6657ec2f9e8d27f76f1fd63`; the contract harness was aligned and strengthened in `9ff82c1d3bf3735697542d1e3076aaf90a400b96` and `c6cf76b49b933e8c6b1971bceaab4a1dccb0a8ee`.
- Exact-head ServerApp CI #1606 passed on `628b3c3`. The later exact-head CI #1615 passed on `ad6020d17c33cd33a73f69cb97d930cf778f3bca`. The latest exact-head ServerApp CI #1623 passed on `c6cf76b` after the reusable Core adapter and expanded contract checks were added: https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52040376526.

### Boundary at the in-memory checkpoint

The in-memory milestone proved Core semantics only; it did not itself prove process-restart durability, crash recovery, torn-tail repair, cross-process locking, or durable receipt recovery. Section 12 records the subsequent generic file-backed adapter and its separate evidence. The existing `FileBotBuildRegistryStore` remains a separate bot-build-specific implementation; its durability tests do not turn it into a generic aggregate adapter.

### Gate after the in-memory checkpoint

The next gate at that point was a separate generic file-backed adapter. That work is now recorded in section 12. City owns City events and reducers; Bunnies collectibles remain domain-owned; ServerApp supplies the authorized durable boundary, not domain semantics.


## 12. Generic file-backed aggregate journal — 2026-12-27

A separate generic file-backed implementation now exists in `src/ServerApp.FileStore/FileAggregateStore.cs`. It implements the existing `IAggregateStore` contract and does not reuse bot-build-specific serialization or domain records.

### Journal and recovery guarantees

- Each append is one checksummed, schema-versioned journal frame containing the complete aggregate key, expected revision, idempotency key, ordered immutable event envelopes, host-stamped metadata, dependency provenance, canonical payload bytes, and the commit identity derivable from that command. The receipt and batch therefore share one frame and one durability barrier.
- A successful append uses an exclusive sidecar lock, appends one complete frame, and crosses `FlushAsync` plus `Flush(flushToDisk: true)` before returning `Committed`.
- The idempotency receipt is resolved before expected-revision comparison. Exact retries after restart return the original receipt, including when later commands have advanced the aggregate. Changed canonical request content returns idempotency conflict.
- A write failure after writing begins returns `OutcomeUnknown`; the caller must retry the exact same canonical command with the same idempotency key. A retry resolves whether the frame survived the durability boundary. Lock acquisition has a bounded timeout and fails with `TimeoutException`.
- Recovery replays per-aggregate compare-and-swap history, reconstructs event records and idempotency receipts, truncates only an incomplete final frame, fails closed on a complete checksum-corrupt frame or unsupported journal schema, and crosses a durability-confirmation flush before exposing recovered state. Thus a readable frame from a prior `OutcomeUnknown` write is not treated as committed until recovery re-establishes the durability barrier.
- Frame, payload, event-count, string, and total journal sizes are bounded. The journal has a 512 MiB limit; appends stop at that limit because compaction is not yet implemented.

### Executable file-store evidence

`AggregateFileStoreContractChecks` now exercises:
- durable multi-event append and ordered recovery after constructing a new store instance;
- exact idempotency receipt replay after restart and after a later aggregate revision;
- torn-final-header repair followed by a successful next append;
- complete checksum corruption and unknown schema rejection;
- revision arbitration between separate store instances and separate OS processes;
- bounded lock wait under a deliberately held exclusive lock;
- duplicate event ID rejection without partial batch publication.

Exact-head ServerApp CI #1641 passed on `b462a1e`; the latest exact-head CI #1645 passed on `11291dd` after adding the recovery durability-confirmation barrier: https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52042270840. Both include the Core, FileStore build, generic aggregate journal checks, existing bot-build durability checks, host authentication checks, railway checks, and remaining host contract suites.

### Explicit limitations

This is the first durable adapter, not a production shared-world service. It currently uses one journal and one exclusive writer lock for all aggregate keys. It has no compaction/checkpoints, opaque bounded history cursors, retention epochs, snapshots, backup/restore procedure, encryption-at-rest policy, replication, production host registration, or City/Bunnies/Experiences integration. History reads replay the retained journal and are bounded only by the journal's configured total size, not by continuation cursors. The 512 MiB stop condition is deliberate fail-closed behavior until compaction is designed and tested.

The adapter proves restart recovery and cross-process writer arbitration for this local file-journal implementation. It does not establish network-filesystem guarantees or multi-host distributed consistency.

### Next gate

1. Add deterministic bounded history pages with opaque cursors, expiry, and explicit retention-gap outcomes.
2. Add checkpoint/compaction with crash-safe install/rotation and replay validation.
3. Add fault-injection coverage for ambiguous flush outcomes and retry resolution.
4. Define backup/restore and file-permission/encryption deployment policy.
5. Only then register the adapter behind the authenticated ServerApp host boundary and build the two-visitor shared-world harness. Bunnies, Economy, Experiences, and City retain their domain vocabularies, reducers, and private-state boundaries.


## 13. Bounded aggregate history cursors — 2026-12-27

The aggregate store no longer exposes an unbounded ReadHistoryAsync operation through IAggregateStore. History is read through ReadHistoryPageAsync, with a required page size from 1 through 500 and an optional opaque continuation cursor.

- AggregateHistoryPage returns the aggregate's observed revision, retention epoch, a bounded ordered event page, and an optional next cursor.
- Cursor outcomes are explicit: Success, CursorExpired, CursorInvalid, and RetentionGap. Invalid, expired, and gapped cursors return no events and no continuation token; callers must not silently resume at the latest position.
- Tokens are authenticated with a process-ephemeral HMAC key and bind the full aggregate key, next event index, retention epoch, process instance, and 15-minute expiry. They work across store instances in the same process, but a process restart deliberately expires outstanding cursors. A caller can start a fresh read from the first retained page.
- The in-memory and file-backed adapters both implement the same page contract. Contract checks exercise page ordering and bounds, cursor opacity, aggregate-key binding, tamper rejection, expiry, and cross-instance continuation in the same process.
- AuthorizedAggregateStore authorizes each page read before invoking the underlying adapter. The unbounded history API was removed from the interface and its adapters.
- The aggregate-head ReadAsync result contains only the current revision and retained event count; it no longer materializes the complete event history. Paged history is the only event-history read path.

At this checkpoint the retention epoch is initialized to 1 and no compaction has occurred, so RetentionGap is a reserved, explicit contract outcome for a future compaction boundary; the current implementation cannot yet produce a retention gap. The file journal still replays its retained history to serve each page and remains capped at 512 MiB. This improves caller-visible memory/response bounds, not journal scan complexity or storage growth.

### Next gate

Implement crash-safe checkpoints and compaction. The checkpoint must preserve per-aggregate revisions, all idempotency receipts needed by the documented retry horizon, event-ID uniqueness policy, and the retention epoch. Install/rotation must survive interruption at every filesystem boundary; old cursors must receive RetentionGap after a committed retention-epoch change, never a silently shifted page. Add deterministic crash-point/fault-injection checks before changing the 512 MiB stop condition. Cursor tokens currently expire on process restart and must not be described as durable resume tokens.


## 14. Checkpoint and compaction safety contract — next implementation gate

The existing bot-build registry checkpoint is useful evidence for checksums, temporary-file installation, and torn-tail recovery, but its domain snapshot cannot be reused as the generic aggregate checkpoint. Generic compaction must preserve opaque domain state without teaching ServerApp domain reducers.

### Checkpoint contents and ownership

- A domain projector supplies an opaque checkpoint for one complete aggregate key: snapshot schema identity/version, covered aggregate revision, canonical payload bytes, and checksum. ServerApp verifies framing, identity, revision bounds, and checksum; it does not interpret or rewrite the domain payload.
- Compaction may prune only event records at or below the checkpoint's covered revision. Events after that revision remain in ordered history. The read contract must expose the checkpoint and the earliest retained event revision so a domain adapter can load the snapshot and replay only the suffix.
- Preserve event-ID uniqueness across compaction. Until a deliberate, documented retention policy exists, the checkpoint retains the aggregate's event-ID index rather than silently allowing an old ID to be reused.
- Preserve idempotency receipts across compaction. The receipt index retains the aggregate key, idempotency key, a store-computed canonical-request fingerprint, and the original receipt. The store computes the fingerprint from every immutable command/envelope field and payload; callers never supply a trusted digest. Until a retry-retention horizon is explicitly chosen, receipts are retained indefinitely.
- Increment the retention epoch atomically whenever compaction prunes history. Every pre-compaction cursor then returns RetentionGap with no events. New reads begin at the first retained event and must load the corresponding checkpoint first. A page must not silently translate an old event offset into a new history position.

### Crash-safe generation install

Do not overwrite the active journal in place. Use immutable generation files and one atomically replaced active manifest:

1. Under the exclusive store lock, validate the complete current generation and all supplied checkpoints.
2. Write the next generation's checkpoint file and empty journal file under temporary names; flush each file to disk and validate its checksum.
3. Write a temporary manifest naming the new generation, checkpoint digest/schema, journal identity, and incremented retention epoch; flush it.
4. Atomically replace the active manifest. This is the generation commit point.
5. Only after the new manifest is installed and validated may older generation files be garbage-collected.

Recovery reads the active manifest first and fails closed if any referenced file is missing, malformed, or checksum-invalid. Before the manifest switch, the old generation remains authoritative and temporary files are ignored. After the switch, the new generation is authoritative even if cleanup did not run. Recovery must never guess which generation is newer or fall back to an older generation after the manifest has committed.

### Required fault-injection matrix

Inject termination/failure after: checkpoint temp creation; partial checkpoint write; checkpoint durable flush; new journal creation; journal durable flush; manifest temp write; manifest durable flush; manifest replacement; and old-generation cleanup. For every point, reopen in a fresh process and prove either the complete old generation or the complete new generation is selected—never a mixed pair. Also verify checksum/schema rejection, idempotency retry after compaction, event-ID reuse rejection, cursor RetentionGap, and read-after-commit.

The 512 MiB journal hard stop remains in force until this generation protocol and its crash matrix pass. Local filesystem behavior is the only supported durability target at this stage; network filesystems and multi-host consistency are not implied. Backup/restore and encryption-at-rest policy remain prerequisites to production registration.

## 15. Opaque checkpoint envelope contract — implementation slice

`AggregateSnapshotCheckpoint` now exists in `ServerApp.Core` as the first executable slice of section 14.

- The domain supplies the complete aggregate key, covered committed revision, snapshot schema identity/version, canonical opaque payload bytes, and SHA-256 checksum.
- The constructor takes defensive copies of payload and checksum bytes. Public byte access returns copies so callers cannot mutate the checkpoint after construction.
- `ValidateFor` checks that the checkpoint belongs to the requested aggregate, does not claim a revision beyond the current committed head, and has a valid SHA-256 digest using fixed-time comparison.
- `Create` is a convenience factory that computes the digest over the exact canonical payload bytes.
- The store does not deserialize, interpret, normalize, or project the domain payload. A successful envelope validation says nothing about whether the domain snapshot semantically represents its claimed revision; that remains the domain projector's responsibility.

Core contract checks cover caller-buffer mutation, defensive reads, valid same-key revision bounds, aggregate mismatch, future revision rejection, and digest tampering. This is only a validated value contract: `FileAggregateStore` still uses its single append-only journal, has no checkpoint persistence or compaction API, does not advance retention epochs, and retains the 512 MiB fail-closed limit.

### Next implementation slice

Implement a generation manifest and checkpoint/journal generation reader first, without deleting or compacting the current journal. Prove manifest parsing, checksums, generation identity, and old-vs-new selection under injected failures. Then wire the writer's atomic manifest switch and compaction while preserving the complete receipt index and event-ID index. Keep the existing journal format readable as generation zero for migration; never auto-migrate by destructive rewrite. Only after crash-point recovery tests pass may old generations be garbage-collected or the size limit be reconsidered.

## 16. Generation manifest reader/validator prototype — implementation slice

`AggregateGenerationManifestCodec` now provides a strict, checksummed binary manifest format and a non-destructive active-generation resolver in `ServerApp.FileStore`.

- With no active manifest, the resolver identifies the existing `aggregate-events.journal` layout as legacy generation zero (retention epoch 1); it does not rename, rewrite, or migrate that journal.
- A manifested generation requires a positive generation number and retention epoch, non-empty journal identity, and a journal filename exactly bound to that generation number and identity.
- Optional checkpoint metadata is all-or-nothing and binds the checkpoint filename, schema identity/version, covered revision, and SHA-256 digest. The resolver verifies the referenced checkpoint file digest before returning its path.
- Manifest framing has a fixed magic/schema, bounded length and strings, strict UTF-8 decoding, a SHA-256 checksum verified in fixed time, and rejection of trailing bytes, path substitution, and malformed metadata.
- Referenced journal/checkpoint files must exist; the journal and checkpoint are subject to explicit recovery-size bounds.

Contract checks cover legacy generation-zero resolution, manifest encode/decode, immutable file references, checksum tampering, path traversal/substitution, missing journal, and checkpoint-file corruption.

### Deliberate boundary

This is a validated format/resolver prototype, not yet wired into `FileAggregateStore`. The store still reads and appends only the legacy journal path; it does not yet load checkpoint state, validate a generation journal header against the manifest identity, write a manifest, switch generations, or compact. The checkpoint payload remains domain-opaque. No old generation is deleted and no active manifest is installed by this change. The 512 MiB hard stop remains unchanged.

### Next implementation slice

Add a generation journal header that cryptographically binds the on-disk journal to the manifest's journal identity. Then make recovery resolve the active manifest and validate the journal header before replay; retain generation zero as the exact legacy path. Only after reads are generation-aware should append and compaction write immutable next-generation files and atomically replace the active manifest.

## 17. Manifest-bound generation journal header — implementation slice

`AggregateGenerationJournalHeaderCodec` now defines the immutable 76-byte header for a manifested journal generation. It binds the journal file to the manifest's generation number, retention epoch, and journal identity, with a fixed magic/schema and SHA-256 checksum verified in fixed time.

`AggregateGenerationManifestCodec.ResolveActive` now validates that header after resolving a manifested journal reference. A file with a valid manifest but a mismatched generation identity is rejected. Legacy generation zero remains the existing raw `aggregate-events.journal` file and is not rewritten or given a synthetic header.

File-store contract checks now include a tampered journal identity with a recomputed header checksum, proving the resolver checks manifest/header identity rather than relying only on the header digest. Exact-source ServerApp CI #1697 passed on `ea9c025`: https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/52166986523.

### Deliberate boundary

The resolver and header codec are still not wired into `FileAggregateStore`. The store continues to read and append the legacy journal path. It does not yet skip a generation header during replay, restore checkpoint-covered aggregate state, inherit a manifest retention epoch, append to a manifested journal, write a generation, or switch the active manifest. No compaction or garbage collection is implemented; the 512 MiB hard stop remains.

### Next implementation slice

Wire generation-aware recovery before introducing any generation writer: resolve the active descriptor under the existing exclusive lock; preserve generation zero behavior exactly; for manifested generations validate and skip the fixed header; fail closed on a checkpoint-bearing manifest until checkpoint state restoration is implemented; initialize the cursor retention epoch from the active manifest; and use the resolved active journal path for reads, tail repair, and appends. Add reopen, page, retry, and append tests against a manifested no-checkpoint generation. Only then implement checkpoint restoration and generation switching.

## 18. FileAggregateStore active-generation recovery — implementation slice

`FileAggregateStore` now resolves the active generation under its existing exclusive sidecar lock before reading or appending.

- With no active manifest, the exact legacy `aggregate-events.journal` path and zero-byte frame offset remain unchanged.
- With a manifested generation, recovery validates the manifest-bound journal header, begins frame replay immediately after the fixed header, and initializes history cursors from the manifest retention epoch.
- Append, journal-size checks, torn-tail repair, and the recovery durability-confirmation flush all target the resolved active journal path rather than a hard-coded legacy filename.
- A checkpoint-bearing manifest is validated by the resolver but rejected by `FileAggregateStore` with `NotSupportedException` until checkpoint-covered aggregate state restoration exists. It is never silently replayed as an empty aggregate.
- A manifested generation without a checkpoint can now be read, appended, and reopened. Contract checks prove retention-epoch propagation, durable append/reopen, and fail-closed behavior for checkpoint-bearing manifests.

### Deliberate boundary

This wires generation-aware journal recovery, not generation creation. There is still no API to write a checkpoint, create a next generation, atomically replace the active manifest, advance the retention epoch, compact history, or garbage-collect old files. The current append-only journal and 512 MiB hard stop remain. The manifest format is a local-filesystem protocol only; network filesystems and multi-host consistency are not implied.

### Next implementation slice

Implement a crash-safe generation installer that writes and flushes the immutable checkpoint and journal header/files, validates them through the same resolver, then atomically replaces the active manifest as the single commit point. Inject failures before and after each file creation/write/flush and manifest replacement; fresh-process recovery must select the complete old or complete new generation. Preserve the receipt and event-ID indexes in checkpoint metadata before enabling any pruning.

## 19. Canonical command fingerprints for compactable receipts — implementation slice

`AggregateAppendCommand.ComputeCanonicalFingerprint` now produces a versioned SHA-256 fingerprint over the complete immutable command: full aggregate key, expected revision, idempotency key, ordered event IDs/types/schema versions, UTC occurrence timestamps, actor/correlation/causation metadata, sorted dependency provenance, and exact canonical payload bytes.

`FileAggregateStore` now retains this store-computed fingerprint alongside the original receipt instead of retaining the complete command object in its in-memory receipt index. Recovery recomputes the fingerprint from each journal frame. A retry compares fingerprints in fixed time; callers cannot supply or override the digest. This creates the receipt-index primitive needed for checkpoint metadata without changing the journal frame format.

Core contract checks prove deterministic fingerprints for exact retries and changed fingerprints for actor metadata, payload, or event-order changes. This still does not persist a compacted receipt index: the current journal retains the original commands and the file store reconstructs fingerprints by replay. Checkpoint file serialization and restore remain future work.

## 20. Defensive event payload views — fingerprint integrity

`AggregateEventDraft.CanonicalPayload` now returns a defensive byte copy rather than exposing the backing array through `ReadOnlyMemory<byte>`. This closes the `MemoryMarshal.TryGetArray` escape hatch that could otherwise mutate an event after a command fingerprint had been computed.

Core contract checks now deliberately obtain the array behind the returned read-only memory view, mutate that copy, and verify the command's canonical fingerprint remains unchanged. Fingerprint determinism and binding of actor metadata, payload bytes, and event order remain covered.

This is important for future persisted receipt fingerprints: the command bytes being hashed must remain immutable for the entire lifetime of the command and retry. The defensive getter has an allocation cost; a future optimized internal span path may be added only if it preserves the same public immutability guarantee.

## 21. Checkpoint-set codec — preserve opaque snapshots and storage indexes

`AggregateCheckpointSetCodec` now defines a versioned, checksummed file format for a set of aggregate checkpoints. Each entry stores the domain-owned opaque `AggregateSnapshotCheckpoint` envelope plus the storage metadata required to preserve behavior after pruning:

- the full aggregate key and covered revision, snapshot schema identity/version, exact opaque payload bytes, and the payload SHA-256 digest;
- the complete event-ID uniqueness index for the pruned prefix;
- every idempotency receipt committed at or before the covered revision, including its original commit identity, ordered event IDs, and store-computed canonical request fingerprint.

The entry constructor rejects duplicate event IDs and idempotency keys, receipts for another aggregate, receipts beyond the snapshot's covered revision, replay-marked receipts, and receipts whose event IDs are absent from the uniqueness index. The codec validates bounded counts and lengths, strict UTF-8, schema/magic, payload digests, file checksum, and trailing-byte absence. The domain payload remains opaque.

File-store contract checks cover round-trip preservation of snapshot bytes, event IDs, receipt fingerprints and original receipts; whole-file tampering; receipts beyond the covered revision; missing event IDs; and duplicate aggregate entries.

### Deliberate boundary

This is a codec and invariant gate only. `FileAggregateStore` does not yet write or restore checkpoint sets, and `ResolveActive` still rejects checkpoint-bearing generations at the store boundary. No journal history is pruned, no retention epoch advances, and no generation installer or crash-point matrix exists. The 512 MiB cap remains.

### Next implementation slice

Wire checkpoint-set restore into `RecoverAndLoad`: initialize aggregate revision and pruned event-ID indexes from each checkpoint entry, restore receipt fingerprints before replay, then replay only journal suffix commands. Expose the restored checkpoint and earliest retained event revision to domain readers. Add restart/retry/duplicate-ID tests before implementing compaction or manifest switching.

## 22. Checkpoint-set restoration before journal suffix replay

`FileAggregateStore.RecoverAndLoad` now restores a manifested checkpoint set before replaying its generation journal:

- The active manifest's checkpoint schema identity/version and maximum covered revision are checked against the decoded checkpoint set.
- Each aggregate begins at its checkpoint's covered revision, with the domain-opaque snapshot retained on the aggregate read result.
- The pruned-prefix event-ID uniqueness index is restored before any suffix event is replayed.
- Original idempotency receipts and canonical command fingerprints are restored before replay, so a lost-response retry resolves before expected-revision validation even after compaction.
- Journal frames are then replayed from the generation header onward. The aggregate's earliest retained event revision is exposed on both aggregate-head reads and bounded history pages.
- A checkpoint-bearing manifest with unsupported schema or inconsistent checkpoint-set revision fails closed.

The file-store contract now builds a checkpoint generation, restores it in a fresh store, verifies head revision/snapshot/earliest-history boundary, retries the original command, rejects reuse of a pruned event ID, appends a post-checkpoint event, and reopens to verify the suffix.

### Deliberate boundary

This proves checkpoint restore from a manually installed, validated generation; it does not create such a generation. There is still no `CompactAsync` or generation installer, no atomic active-manifest replacement, no pruning of the legacy journal, and no crash-point fault injection. The 512 MiB hard stop remains. Domain snapshot semantics remain the domain projector's responsibility.

### Next implementation slice

Implement the compaction operation and generation installer. Under the exclusive lock, verify that every supplied checkpoint belongs to the current aggregate and covers no future revision; build the checkpoint set from the pruned event-ID and receipt indexes; copy only commands after each aggregate's covered revision into the new journal; flush immutable checkpoint and journal files; validate the candidate generation; and atomically replace the active manifest as the commit point. Inject failures at every boundary and verify fresh-process recovery selects a complete old or new generation.

## 23. First compaction installer and generation-switch crash matrix

`FileAggregateStore.CompactAsync` now accepts domain-supplied checkpoints and installs a new immutable generation:

- It validates each checkpoint against an existing aggregate and current head, rejects revision regression, and preserves previously checkpointed aggregates not included in the current request.
- It builds checkpoint entries from the cumulative pruned-prefix event-ID index and every original receipt/fingerprint at or before each covered revision.
- It preserves command frames after each aggregate's covered revision, including complete multi-event command batches, in original journal order.
- It writes checkpoint and journal temp files with `WriteThrough` and an explicit disk flush, moves them to immutable generation filenames, writes and validates a temp manifest, and validates the candidate by running the full recovery path before switching.
- The active-manifest replacement is the single generation commit point. Failures before replacement leave the old manifest (or legacy generation zero) authoritative. A failure reported after replacement returns `OutcomeUnknown`; callers must resolve by reading the active store.
- Old generations and orphan temp/final files are deliberately retained. This slice does not garbage-collect files.

An internal fault-injection seam covers checkpoint temp creation/flush, journal temp creation/flush, checkpoint/journal installation, manifest temp creation/flush, candidate validation, and manifest replacement. The contract matrix launches a separate `dotnet` child process and terminates it with `Environment.Exit` at each boundary. The parent then opens a fresh FileAggregateStore and verifies it selects the complete old generation before the switch or complete new generation after the switch. A successful-compaction test verifies cursor `RetentionGap`, receipt replay, duplicate event-ID rejection, and post-checkpoint suffix append/reopen.

### Durability boundary

These tests terminate a separate process at each installer boundary and reopen the store in the parent process. They do not prove power-loss behavior, storage-controller cache persistence, directory-entry durability on every filesystem, network-filesystem semantics, or multi-host consistency. The active manifest is switched by same-directory replacement; no old generation is deleted. The 512 MiB journal/checkpoint-set limits remain. Backup/restore and encryption-at-rest policy remain production prerequisites.

### Next implementation slice

Run the full exact-source CI and Pages evidence gate. Then test repeated/ambiguous compaction requests and outcome-unknown resolution, examine power-loss/directory-entry durability on supported filesystems, and define safe generation garbage collection. Do not lift the 512 MiB cap or register this adapter as production shared-world authority until those gates pass.

## 24. Partial aggregate compaction and candidate equivalence

Compaction may checkpoint a subset of aggregates. Existing checkpoints for omitted aggregates are carried forward; aggregates without any checkpoint retain their complete command history in the new journal. Candidate validation compares aggregate cardinality, current revisions, complete event-ID sets, receipt cardinality, canonical fingerprints, original commit identities/revisions, and ordered receipt event IDs before the active manifest can switch.

Contract coverage now includes a two-aggregate case where only one aggregate is checkpointed: its covered prefix is pruned, its suffix remains, and the uncheckpointed aggregate's full history is replayed intact. The installer fault matrix still requires a fresh reopen after every pre- and post-manifest-switch failure.

The 512 MiB caps remain. Old generations are retained indefinitely in this slice; safe garbage collection, subprocess termination tests, power-loss/directory-flush guarantees, backup/restore, encryption-at-rest, and production registration remain open gates.

## 25. Outcome-unknown compaction retry resolution

`CompactAsync` now detects an exact already-installed result before allocating another generation. It compares the active checkpoint-set bytes and the complete active journal bytes (including the current suffix) against the candidate bytes derived from the retry request. If both match the active manifest's checkpoint schema/revision, it returns `Committed` with the existing generation and retention epoch.

This resolves the important case where the active manifest replacement succeeded but the caller observed `OutcomeUnknown`: retrying the same checkpoint request does not advance the generation or retention epoch a second time. It also remains a no-op if additional commands were appended after the first switch, provided the checkpoint prefix is identical and the active journal exactly matches the rebuilt suffix.

Contract coverage injects a failure immediately after manifest replacement, appends a later suffix event, retries the same checkpoint request, and verifies the existing generation/epoch remain unchanged while both suffix events and the checkpointed receipt remain intact. A materially different checkpoint payload or different retained history produces different candidate bytes and does not take the no-op path.

Exact-source ServerApp CI #1746 passed on `f46fb52`, including the corrected retry comparison: checkpoint-set files are compared byte-for-byte, while journal suffix frames are compared after the fixed generation header because the generation identity and retention epoch necessarily differ between the already-active and proposed next generation. The contract test retries after an injected post-switch `OutcomeUnknown`, appends another suffix command, retries the same checkpoint again, and verifies the same generation and retention epoch remain active.


## 26. Durable file aggregate store — current checkpoint (2026-12-27)

The domain-neutral aggregate persistence path has advanced beyond the in-memory contract prototype. `ServerApp.FileStore.FileAggregateStore` implements the generic `IAggregateStore` contract with an append-only, checksummed journal and a single exclusive local-filesystem lock.

The implementation now includes:

- Atomic command frames that bind the complete ordered event batch to its canonical command fingerprint and original idempotency receipt.
- Expected-revision compare-and-swap, aggregate-scoped event-ID uniqueness, and durable retry resolution before stale-revision checks.
- Write-through append plus explicit disk flush, explicit `OutcomeUnknown` after an ambiguous write, and exact-command retry resolution.
- Bounded history pages with signed, process-scoped cursors, retention epochs, expiry, and retention-gap outcomes.
- Versioned checkpoint-set serialization preserving opaque domain snapshots, pruned-prefix event-ID indexes, and original idempotency receipts/fingerprints.
- Immutable journal/checkpoint generations, manifest-bound journal identity, candidate recovery validation, and active-manifest replacement as the generation commit point.
- Partial aggregate compaction, suffix preservation, and exact already-installed compaction retry resolution.
- Subprocess crash injection at generation-install boundaries, with fresh-process recovery checks for complete old-vs-new generation selection.

Validation evidence: aggregate compaction and the ten-boundary subprocess crash matrix passed exact-source ServerApp CI #1747 on `f46fb52`. The later ServerApp CI #1762 passed on `2976f43`, including subsequent host-boundary changes. Current `development` head `343063c` is one commit ahead of that CI SHA; the only intervening change is `assets/sith-policy.json`, confirmed by commit comparison, so no ServerApp source or test file changed after the successful CI run.

### Remaining durability and production boundaries

This is a durable local-filesystem adapter, not a production shared-world service. The following remain explicit gates:

- No power-loss or storage-controller-cache guarantee is established; subprocess termination is not a power-failure test, and directory-entry durability varies by filesystem.
- Network filesystems, multi-host locking/consistency, replication, and multi-visitor authority are not supported or claimed.
- Old generations and orphan files are retained; safe garbage collection and backup/restore procedures remain open.
- Encryption-at-rest and operational key management are not defined.
- Journal and checkpoint-set size caps remain 512 MiB; no cap has been lifted.
- No City/Bunnies shared-world adapter or production host registration is implied. Domain snapshot projection and authorization remain domain/host responsibilities.

The next gate is operational hardening on explicitly supported local filesystems: document and test directory-flush/power-loss assumptions, define backup/restore and encryption policy, establish safe generation garbage collection, and only then review production host composition. Do not describe this as multi-host persistence or register it as shared-world authority before those gates pass.
