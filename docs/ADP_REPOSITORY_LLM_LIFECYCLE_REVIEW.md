# Repository LLM lifecycle — state-model validation

**Status: architecture review; four-state model is a useful starting projection, not a proven complete state machine.**

This review treats the proposed State 0–3 model as a hypothesis and compares it with the current ServerApp and FSM_Execution implementations. It does not assume the proposed state count is correct.

## Finding

The four states describe the repository's broad work/interaction mode:

| Proposed state | Useful meaning | Validation |
|---|---|---|
| 0 — Dormant | No active repository LLM turn is expected | Valid as a repository-level scheduling mode. It does not, by itself, specify whether a shared authenticated transport endpoint exists. |
| 1 — Developing | Repository work, evidence review, and prompt preparation | Valid as a broad work phase, but it contains several independently recoverable operations. |
| 2 — Awaiting response | One exact outbound turn is outstanding | Incomplete unless delivery/dispatch status is represented separately. |
| 3 — Processing response | A correlated response is being interpreted and dispositioned | Too broad to represent approval, execution, and reconciliation outcomes on its own. |

**Do not simply add every discovered condition to the RepositoryLlmState enum.** The four values may remain useful as the repository scheduler's top-level mode while separate, durable state machines describe delivery, response admission, approval, and operation execution.

## Confirmed gap: prepared is not the same as sent

JsonlRepositoryLlmLifecycleJournal.PersistExpectedResponseBeforeSend durably records State 2 before its caller sends the prompt. This is the correct ordering for preventing a response from arriving before its expected identity exists.

However, a process can fail after that journal write and before the provider call. On restart, the repository projection says AwaitingResponse even though no prompt may have left the host. A failure after the provider accepted the request but before the host recorded the outcome is different again: delivery is indeterminate.

The existing JsonlHeadlessAiTurnJournal helps: it writes a Pending invocation before provider execution, returns a stored result for an exact completed duplicate, and refuses to invoke a duplicate Pending identity automatically because the provider outcome is indeterminate. This is an important safety boundary, but it does not make the repository-level journal's State 2 synonymous with confirmed delivery.

Recommended delivery lifecycle (the exact statuses still need contract tests):

1. **Prepared** — canonical prompt, provider/model route, request identity, candidate identity, and response contract are fixed and durably recorded.
2. **Dispatching** — the provider invocation is about to occur, under its own idempotency identity.
3. **Accepted / queued** — the provider positively confirms acceptance, where the provider offers a meaningful acknowledgement. This is not a completed response.
4. **OutcomeUnknown** — timeout, connection loss, process crash, or ambiguous provider result means the host cannot safely infer whether the provider received the prompt.
5. **ReconciliationRequired** — recover by querying provider state or escalating; never blindly resend an indeterminate invocation.
6. **AwaitingResponse** — use only when the host has sufficient evidence that the prompt was accepted and a response is expected.

If the provider contract cannot distinguish accepted from unknown, preserve that uncertainty explicitly rather than inventing a successful dispatch state. A durable substate on the turn/dispatch record may be better than a new repository enum value.

## Other lifecycle dimensions the four states do not model

### Response ingress and admission

A transport event is not yet an accepted response. The host may need distinct durable dispositions for:

- transport receipt;
- authenticated sender/provider identity;
- exact request/task/candidate/turn correlation;
- supported response-schema validation;
- accepted response identity;
- rejected, duplicate, stale, expired, or malformed response.

Unsolicited or mismatched signals must not create an expected-response record or trigger artifact retrieval or operation processing. Rejections should be auditable without allowing an unauthenticated sender to mutate the active request's lifecycle.

State 0 also needs a precise transport interpretation: **no repository-scoped subscription, polling, dequeue, or response processing** is clear. Whether a shared ingress endpoint remains online for other repositories is a separate host/transport decision. The endpoint must not turn an inbound payload into repository activation.

### Proposal and human approval

A valid response can contain several proposed operations. Each proposal may be:

- parsed and schema-valid;
- denied by policy;
- awaiting human approval;
- approved or rejected by a human;
- expired or superseded;
- ready for execution.

Approval is not execution authorization by itself. The host must revalidate the exact task, candidate, current policy, and narrow capability at the execution boundary. One response may contain multiple operations with different dispositions, so a single response-level State 3 cannot represent all of them without a separate operation ledger.

### Operation execution and recovery

Each approved operation may be queued, executing, succeeded, failed, cancelled, or outcome-unknown. A crash after an external side effect but before recording success requires reconciliation, not blind replay. These states belong to the operation/execution lifecycle and should correlate to the accepted response and exact candidate.

### CI evidence and task lifecycle

CI evidence is already correctly treated as a separate lifecycle. Trusted exact-candidate failure may move a task to RepairRequired; trusted success may make it ReviewReady. Neither a CI result nor an LLM response authorizes the other's actions. Keep evidence trust, task state, LLM turn state, approval state, and execution state as separately owned facts.

## Implementation audit of the current journal

The current implementation is a useful first durable projection, but it is not yet production-ready as a multi-process lifecycle authority.

1. **Cross-process serialization is implemented and has initial independent-process proof.** Each repository lifecycle read and transition acquires an exclusive sidecar lock file and reloads the append-only journal while holding that lock. The contract suite now launches separate .NET processes to race one repository transition (exactly one succeeds), replays a durable append after the writer process exits, and kills a process holding the sidecar lock before verifying that a waiting process acquires the released lock and completes a valid transition. Exact head `6ce0eedcbbb97d2a1618e6503d82d2673ef2cb57` passed [ServerApp CI #46348889397](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46348889397). This is evidence for the tested Ubuntu runner/local filesystem only. Bounded lock-acquisition timeout coverage is now passing in the process-level contract suite; only shared/network-filesystem semantics and any additional platform-specific operational review remain open in [issue #27](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/27).
2. **Dispatch outcome is not part of the repository journal.** State 2 is written before send, but the journal has no Prepared/Dispatching/Accepted/OutcomeUnknown transition or provider acknowledgement identity.
3. **Expected identity is incomplete.** Provider identity, model/deployment identity, canonical prompt fingerprint, and provider invocation/idempotency identity are not yet included in RepositoryLlmExpectedResponse. These are required to prevent accidental cross-provider or changed-prompt correlation.
4. **Timeout-before-expiry is rejected.** TerminateExpectedResponse(..., "timeout", now) now requires now >= the exact expected response's ExpiresAt. An early timeout throws without changing the AwaitingResponse snapshot; the contract suite covers both premature rejection and the expired timeout path. Cancellation and policy denial retain their distinct timing/authority requirements.
5. **Pre-admission terminal authority is restricted.** The journal API now permits only host-owned timeout and cancellation while a response is AwaitingResponse. It rejects `malformed` and `policy-denied` labels at this stage, so a caller cannot terminate an outstanding request merely by presenting its request ID. Once an exact authenticated response is admitted, policy denial belongs in correlated per-operation dispositions. A bounded authenticated audit path for malformed ingress remains separate work.
6. **Request identity scope is global in memory.** The journal's used-request-ID set is not scoped by repository. This is safe but stricter than the per-repository snapshot model; document global uniqueness or key the set by repository plus request ID.
7. **Operation disposition is external.** State 3 completion says all proposed operations have been dispositioned, but this journal does not itself prove that each operation has a durable policy/approval/execution disposition. That proof must come from a correlated operation ledger.
8. **Response rejection evidence is coarse.** Exact mismatches correctly do not advance state, but the host still needs a bounded, authenticated audit path for why a candidate response was rejected, without turning rejection logging into a state mutation or denial-of-service vector.

## Required fault-injection matrix before calling this complete

- Crash after expected identity persistence but before provider invocation.
- Crash after provider invocation begins but before a provider acknowledgement is persisted.
- Provider accepts the request, but the HTTP response is lost.
- Crash after response receipt, after authentication, after correlation, and after durable admission.
- Duplicate delivery concurrently to two host processes.
- Two distinct requests racing to transition the same repository.
- Expiry boundary, clock skew, timeout-before-expiry, and cancellation/response races.
- Same response ID presented for different request identities.
- Crash after each proposed operation is approved and after each external side effect but before its result is recorded.
- Replay of a truncated, malformed, reordered, duplicated, or tampered journal record.

Every recovery path must preserve uncertainty, avoid duplicate external effects, and require a new request identity for a genuine retry.

## Recommended architecture

Use a **repository work-cycle projection** (the proposed four states may be sufficient for this layer) plus separately durable, correlated ledgers for:

- prompt construction and provider dispatch;
- response receipt, authentication, correlation, and admission;
- proposal policy and human approval;
- per-operation execution and reconciliation;
- CI evidence and task lifecycle.

The records should share immutable correlation keys (repository, task, candidate SHA, request/turn ID, provider invocation ID, response ID, and operation ID as applicable) without allowing one subsystem to manufacture another subsystem's authority.

## Cross-repository provenance integration update — 2026-11-30

### Separate trusted workflow and candidate checkout identities

The ServerApp integration exposed a real contract gap: the host dispatches the trusted workflow from `refs/heads/development` while the workflow checks out a separately authorized feature candidate. The older CiAi provenance reader required checkout ref and event ref to be identical, so it could not represent this legitimate dispatch shape.

CiAi PR #116 adds an explicit `expectedCheckoutRef` overload while preserving the legacy overloads. The packet now binds, independently:

- provider-observed run head SHA;
- event SHA and event ref;
- candidate checkout ref and SHA;
- trusted workflow-definition ref and SHA;
- event name and, when applicable, independently observed PR head/base identity.

ServerApp PR #24 and FSM_Execution PR #50 currently pin exact CiAi PR #116 head `0bdd4e4d319190812ac00ad10a8d9bda354e98b4`. This is a **temporary exact-SHA dependency on a draft feature PR**, not a claim that the change has landed on CiAi `development`. After the upstream change is accepted into `development`, downstream pins must be advanced to that canonical development commit.

### Host adapter and lifecycle authority

The first ServerApp compile reached the actual CiAi V1 surface and exposed stale assumptions in the host adapter. The corrected adapter now:

- uses the actual nine-argument `CiWorkflowObserverProfile` contract;
- defines the expected `ciai.workflow-evidence` capability/version as receiver-side ServerApp policy, rather than referencing a nonexistent producer enqueuer type;
- re-evaluates the persisted required job through CiAi's `CiRequiredJobPolicy`, using the exact provider-observed run/job facts;
- derives repair actionability only from a trusted, complete failure of the host-registered required job;
- computes a stable failure fingerprint from the provider-observed required-job/step state, excluding run and candidate identities so repeated failure signatures can be compared across attempts;
- leaves `ciai.test-results` diagnostic-only; TRX/report content is not used to authorize `RepairRequired`.

The contract checks prove that a trusted required-job failure can produce a bounded repair attempt, trusted success becomes review-ready, an untrusted failure cannot authorize repair, an unrelated optional-job failure does not authorize repair, and a candidate mismatch cannot mutate task state.

### Exact-head verification

- FSM_Execution PR #50 head `a62e76f85ac13ee4866e767f984351034f0483dc` passed [Execution FSM_API and Fox/Sheepdog Proof #46326641118](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/actions/runs/46326641118), including its pinned CiAi producer-contract checks and project/runtime proof.
- ServerApp PR #24 code head `b92f653828ba7778370710bdb7815e4168cd4627` passed [ServerApp CI #46327436872](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46327436872), including the Execution host build and all host contract checks. The review-document follow-up at head `1ec612c507cf9f3445e62c7806eb8dfb0728dc69` passed [ServerApp CI #46327860279](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46327860279); the subsequent profile-comment clarification at head `be640ec56ba4e05b19f0e0ef1a15808ab20e39a6` passed [ServerApp CI #46328054271](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46328054271).
- The ServerApp Sith Policy check fails on this temporary feature branch because the repository currently has more than the required `development` + `master` branches. Its log confirms the permanent policy is enforcing exactly those two branches. This is an expected feature-branch policy failure, not a build/test failure; the owner retains branch cleanup authority.
- CiAi PR #116's own contract-verification workflow passed at the pinned head. Its Pages workflow assembled and uploaded a Pages artifact; the deploy job was skipped.

### Remaining producer-side delivery gap

CiAi currently has `CiWorkflowEvidenceDelivery` and `FileCiWorkflowEvidenceOutbox` for durable canonical initial packet bytes and idempotency. It does **not** currently expose the packet-specific ArtifactManifest publisher/outer artifact-ready notice enqueuer that ServerApp's receiver-side policy anticipates. ServerApp's receiver capability constants are therefore not proof of a complete producer-to-receiver delivery path.

The producer-side packet publisher/notice enqueuer is tracked in [CiAi issue #118](https://github.com/TrentBest/TheSingularityWorkshop.CiAi/issues/118).

Still required before claiming end-to-end ADP evidence acceptance:

- producer-side immutable artifact publication and metadata-only notice enqueue using the exact existing request/operation/idempotency identity;
- authenticated transport delivery and receipt correlation for that packet delivery;
- live provider adapter and authenticated host listener composition;
- restart/fault-injection proof across packet publication, notice delivery, receipt persistence, and task lifecycle application.

No live workflow dispatch, model-provider invocation, merge, publish, release, deployment, or branch deletion is claimed.

## Decision

The four states are **accepted provisionally as the repository-level work-cycle projection**, not accepted as the complete ADP state machine. The confirmed dispatch ambiguity and the separate approval/execution lifecycles require explicit modeling. The final state count is intentionally undecided until the fault-injection and integration contracts establish which distinctions need durable states versus event dispositions or orthogonal state machines.


## Follow-up hardening — 2026-11-30

The ServerApp lifecycle journal received two focused correctness changes on PR #24:

- **Timeout boundary:** timeout disposition is accepted only at or after the persisted response expiry. A premature timeout is rejected without changing the repository lifecycle state.
- **Cross-process coordination:** each journal operation takes an exclusive sidecar lock and reloads the JSONL history under that lock before reading or transitioning. This prevents two cooperating host instances from making transitions against stale in-memory snapshots. The contract suite creates a second instance before the first instance transitions, then proves the second instance reloads the new state and rejects a stale transition.

Exact-head validation:
- Timeout-boundary head `abc2f09be9fe367d4f2c976dd9199d69749ab182` passed [ServerApp CI #46343731672](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46343731672).
- Cross-process-locking head `fbc90ee76e0c8e3fe0ea02b14ec75aede033c2b2` passed [ServerApp CI #46344046247](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46344046247).

The multiple-instance check was followed by independent-process race, durable-exit replay, and lock-holder termination/recovery checks at exact head `6ce0eedcbbb97d2a1618e6503d82d2673ef2cb57`, which passed [ServerApp CI #46348889397](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46348889397). This does not validate shared/network-filesystem semantics; those remain tracked in issue #27. The bounded lock-acquisition timeout is covered by the later process-level test documented below. A subsequent exact head `20e3ab04e75a81f21faae645b8a7ea7038d35dd6` passed [ServerApp CI #46344490888](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46344490888) after restricting pre-admission terminal dispositions to timeout/cancellation and adding checks that `malformed` and `policy-denied` labels cannot terminate an outstanding response by request ID alone. The journal still has no live provider dispatch/response transport; dispatch outcome ambiguity, provider/model/prompt identity, authenticated malformed-ingress audit, and per-operation disposition ledgers remain separate work.


## Lock-timeout verification — 2026-11-30

The bounded lock-acquisition timeout is now covered by a separate-process contract test. A child process holds the sidecar lock while a competing child attempts a journal read. The contender must fail with the expected `IOException` within the existing ten-second acquisition bound; the test verifies the JSONL bytes are unchanged, releases the holder, and then verifies that a fresh journal instance can read the original Dormant revision. No test-only timeout configuration was introduced.

Exact head `b03f1f7d724c1873e182ac51b3f82aee78c8d99d` passed [ServerApp CI #46350254441](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/46350254441). This extends the prior independent-process race, durable replay, and lock-holder termination/recovery proof. The combined evidence remains limited to the tested Ubuntu runner and local filesystem; shared/network-filesystem locking semantics are not established.

Issue [#27](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/27) remains open only for any additional platform/filesystem semantics investigation and review of the operational assumptions. The implemented process-level scenarios (race, durable-exit replay, lock-holder death/recovery, and fail-closed bounded timeout with byte-preservation/recovery) are covered by passing CI.

The repository lifecycle journal is still not integrated into live host-owned prompt dispatch or authenticated response ingress. This storage verification does not close the separate dispatch/response integration gap.


## Execution provider-boundary audit — 2026-11-30

A source-level audit of the exact FSM_Execution PR #50 dependency head `a62e76f85ac13ee4866e767f984351034f0483dc` clarifies where ServerApp can and cannot safely attach the repository lifecycle projection:

- `ExecutionHeadlessAiTurnCoordinator.InvokeAsync` validates the current task lease and task state, builds the provider-neutral request, asks the HeadlessAi adapter to prepare one immutable request snapshot, and durably records a Pending invocation in `JsonlHeadlessAiTurnJournal` before its single provider call.
- The HeadlessAi adapter's `Prepare` method is local and side-effect-free; `ExecuteAsync` executes that exact prepared snapshot. The result is validated and durably completed before the task lease is checked again.
- An exact duplicate completed invocation returns the stored result. A still-Pending invocation is intentionally treated as indeterminate and is not automatically sent again.
- `ExecutionAgentTurnOrchestrator` then routes the returned proposals through the host operation router. The router rechecks task lease, candidate, policy, capability, and approval identity; approved operations resume from the original completed turn rather than invoking the model again.

This is a strong one-shot invocation/idempotency boundary, but it is **not an external response listener or repository response-admission API**. The current provider call returns its response directly to the invoking host process. The Execution journal's Pending/Completed identity also does not by itself distinguish provider-accepted from provider-outcome-unknown, nor does it populate the repository journal's expected provider/model/prompt identity before dispatch.

Therefore, do not wire `JsonlRepositoryLlmLifecycleJournal` around `AgentTurns.InvokeRepairAndRouteAsync` as if it were an independently authenticated callback channel. The next integration contract must explicitly expose or compose: (1) immutable prepared-request identity before provider invocation; (2) provider/deployment identity and a canonical prompt fingerprint; (3) dispatch accepted versus outcome-unknown/reconciliation-required; (4) the response identity returned by the provider; and (5) the exact point at which response admission is durably recorded before proposal routing. A restart after an indeterminate provider call must continue to fail closed and must not blind-resend.

The audit does not change the existing execution or repository journal formats and does not claim live provider integration. It narrows the required adapter seam against the actual dependency API.

The upstream invocation-port extension is now tracked for coordination in [FSM_Execution issue #38](https://github.com/TrentBest/TheSingularityWorkshop.FSM_Execution/issues/38). That issue records the exact current API boundary and the proposed prepared-turn, dispatch-outcome, durable response-admission, and restart-reconciliation contract. ServerApp remains a consumer of that contract; this documentation link does not imply the upstream seam has been implemented.
