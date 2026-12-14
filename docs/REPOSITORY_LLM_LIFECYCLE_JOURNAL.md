# Repository LLM Lifecycle Journal

**Status:** Implemented host-owned local persistence primitive; independent-process contract checks passed on `development`.  
**Implementation:** `src/ServerApp.ExecutionHost/JsonlRepositoryLlmLifecycleJournal.cs`  
**Evidence:** [commit `7ea7668e`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/7ea7668e44dc343829f81eac037fa3c9dec63fd2), [exact-head CI run 49225567093](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49225567093).

## Purpose and ownership

ServerApp owns the durable lifecycle record for a repository-scoped LLM interaction window. The journal records the host's expected response identity before an outbound prompt may be sent, then admits only the response matching that persisted identity. It does not own provider transport or model semantics.

This is distinct from the CiAi artifact-notice receipt journal. A notice receipt is provisional provider metadata; this journal is a separate state machine for an expected LLM response. Neither record alone authorizes code changes or execution.

## State model

| State | Meaning | Permitted next action |
|---|---|---|
| `Dormant` | No active development turn is in progress. | Host explicitly starts development. |
| `Developing` | Host is preparing a request. | Persist the exact expected response before sending. |
| `AwaitingResponse` | A bounded expected-response identity is durable. | Admit one exact matching response, or record a host-owned timeout/cancellation. |
| `ProcessingResponse` | One exact response has been admitted. | Complete processing using that exact response ID and an explicit host disposition. |

Request identity includes repository, request ID, task ID, candidate SHA, turn ID, response schema, creation/expiry timestamps, and the accepted response ID. Expected-response validity is bounded to at most seven days. Request IDs cannot be reused after they have entered the durable journal.

## Durability and interprocess coordination

- Each operation takes an exclusive sidecar lock using an OS file handle. Lock acquisition is bounded to ten seconds and fails with an I/O error if the bound expires.
- Each operation reloads the append-only JSONL journal while holding the lock. This prevents stale journal instances from making decisions from an old in-memory snapshot.
- A transition is appended and flushed to disk before the method returns its durable acknowledgement.
- Replay validates record shape, state/identity consistency, monotonically increasing per-repository revisions, legal transitions, and request-ID uniqueness.
- An incomplete final JSONL record fails closed. This implementation does not silently truncate or repair the journal.
- Process termination releases the OS-owned lock handle; a later process can reacquire the lock and replay durable records.

The lock is a single-host filesystem coordination mechanism. Do not assume equivalent guarantees on arbitrary network filesystems or across multiple hosts.

## Contract evidence

The exact-head Execution-host contract suite exercises independent processes:

1. Two processes race the same incompatible state transition; exactly one succeeds and the journal contains one valid transition.
2. A process exits after a durable append; a new process replays that state and rejects an illegal duplicate transition.
3. A lock-holder process is terminated; a waiting contender acquires the OS-released lock and completes a valid transition.
4. Lock acquisition times out while another process holds the lock; the journal remains byte-for-byte unchanged and works again after release.

The child process captures standard output and error for actionable failures. The lock-holder and contender use explicit file handshakes; the bounded wait verifies the contender remains blocked while the lock is held.

## Explicit limits

This is a persistence primitive, not a complete autonomous-development response service. It does not implement:

- provider webhooks, polling, long-polling, or response queue consumption;
- automatic timeout scheduling or cancellation delivery;
- model invocation, response parsing, schema validation, or proposed-operation policy;
- human approval, code execution, workflow dispatch, or an FSM_Execution task transition;
- multi-host distributed locking, consensus, snapshots, compaction, retention, or archival;
- a production remote endpoint or public listener.

The host must continue to authenticate the provider/caller, validate the response payload, apply repository/candidate/workflow trust policy, obtain required human approval, and gate every consequential transition. A durable exact-match response admission is not proof that the response is trustworthy or authorized.
