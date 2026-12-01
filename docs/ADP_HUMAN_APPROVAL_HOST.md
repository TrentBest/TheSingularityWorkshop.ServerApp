# ADP Human Approval Host

ServerApp now has a host-lifetime wrapper for Execution's durable human-approval queue.

## Host composition

`HumanApprovalQueueHost` opens the configured JSONL journal and maps the Execution ASP.NET Core approval routes:

- `GET /api/v1/adp/approvals` — list pending requests; optional `repository=owner/name` filter.
- `POST /api/v1/adp/approvals/{approvalId}/decision` — record an explicit `approve` or `reject` decision and required reason.

The host must supply an `IHumanApprovalQueueAuthorizer` when mapping. This adapter intentionally does not invent user authentication, grant anonymous access, or ship a default identity. A real ServerApp web host must implement that interface against its configured authentication and authorization system before exposing the routes.

## GUI contract

The GUI reads the pending request projection from the GET endpoint and renders the repository, task/correlation, candidate SHA, requesting model, operation, rationale, exact proposed arguments, digest, expiry, and status. A human's explicit decision is sent to the POST endpoint; the GUI then refreshes the queue from the server.

The model cannot approve its own proposal. A decision is not itself a repository capability. After approval, the ADP host must revalidate the exact task and candidate, check current policy, and issue a fresh narrow capability before executing the operation.

## Current boundary

This is the host composition adapter and durable queue/API integration. ServerApp's current CLI is not yet an ASP.NET web host, so these routes are not publicly listening endpoints until a web host maps them and provides the required authorizer. The GUI Pages site is not yet connected to a running API. No deployment or production authentication configuration is claimed.


## Repository development and LLM response states

The repository-level State 0–3 model is a provisional work-cycle projection, not a claim that the complete ADP lifecycle has only four states. It is not a continuously active LLM-response listener. The durable `JsonlRepositoryLlmLifecycleJournal` implements the initial repository-level transition projection as an append-only JSONL journal. A separate implementation review has validated the useful boundaries and identified additional dispatch, response-admission, approval, execution, and recovery dimensions; see [ADP Repository LLM Lifecycle Review](ADP_REPOSITORY_LLM_LIFECYCLE_REVIEW.md) before treating this as a complete state machine. It is an explicit host-invoked state machine, not a background service: it contains no response listener, polling loop, dequeue worker, or provider transport. The existing `JsonlHeadlessAiTurnJournal` supplies the separate provider-invocation idempotency boundary: it durably records a pending invocation before provider execution, binds it to task + idempotency key + invocation fingerprint, and stores the validated completed result. A duplicate completed invocation returns the stored result; a duplicate pending invocation is treated as indeterminate and is never sent again automatically after a crash.

| State | Name | Meaning and permitted behavior |
|---|---|---|
| 0 | Dormant | No outbound LLM request exists and no response is expected. Do not subscribe to, poll, dequeue, or process LLM response signals. A response endpoint, if hosted for other states, must reject before authentication or artifact work while this repository is dormant. |
| 1 | Develop | The repository is progressing through its development pipeline after its build. Run the authorized development stages: inspect results, update implementation and tests, refresh documentation/diagrams/evidence, and prepare the next bounded LLM prompt. No LLM response is expected yet. |
| 2 | Await response | Persist the exact outbound request/turn identity and expected response contract before sending the prompt. Only a response bound to that active request, repository, candidate SHA, and turn may be admitted. Unmatched, stale, duplicate, unsolicited, or out-of-order signals do not advance state or trigger artifact processing. |
| 3 | Process response | Validate and interpret the matching response, convert it into typed proposed operations, then route those operations through the registered capability vocabulary, host policy, and approval boundary. Only permitted and authorized operations execute. After processing, the host records the result and explicitly transitions to the next state. |

### State transition rules

- State 0 → State 1 is an explicit host-owned start/dispatch decision. It is not caused by listening for an unsolicited LLM response.
- State 1 → State 2 occurs only after the repository work and evidence are ready, the next prompt is fully assembled, and the expected-response record is durably written. The prompt is then sent using that identity.
- State 2 → State 3 occurs only when the response matches the persisted request identity and response contract. A transport callback alone is not proof of a matching response.
- State 3 → State 1 occurs after the response has been validated, its permitted operations have been dispositioned, and the resulting repository state is ready for another development cycle. If the work is complete, the host may instead return to State 0.
- A timeout, cancellation, malformed response, identity mismatch, or policy denial is a recorded disposition, not permission to accept another response under the old request. Retrying requires a new host-owned request identity.

`JsonlRepositoryLlmLifecycleJournal` persists repository, request ID, task ID, candidate SHA, turn ID, response schema, creation/expiry window, and terminal disposition. State 2 is appended and flushed before `PersistExpectedResponseBeforeSend` returns; the caller may send only after that successful return. `TryAcceptExactResponse` compares every persisted identity field and changes to State 3 only once; mismatched, stale, duplicate, unsolicited, expired, or out-of-order responses return false without advancing state. State 3 completion requires the exact admitted response ID. Timeout, cancellation, malformed response, and policy denial are terminal dispositions; request IDs are remembered across replay and cannot be reused. The journal validates append-only transitions during replay and refuses an incomplete final record. The separate `JsonlHeadlessAiTurnJournal` continues to store the task, idempotency key, invocation fingerprint, and completed provider result. Remaining integration work: connect these explicit journal calls to the actual ServerApp dispatch/response host and HeadlessAi coordinator, add provider/model identity and canonical prompt fingerprint to the repository expected-response record, and prove restart behavior across a real provider handoff. The journal does not send prompts or expose an inbound listener.

### Separation from CI evidence and human approval

The four repository states govern when the LLM is asked and which response may be processed. They do not replace the independent CI evidence lifecycle:

- A trusted exact-candidate CI failure moves the task to `RepairRequired`; it does not itself execute a repair.
- A verified diagnostic report may provide context for a State 2 prompt and the resulting State 3 response.
- The model's proposed operations are still policy-checked. Operations requiring human approval remain queued until an authenticated human decision is recorded.
- A trusted successful candidate becomes `ReviewReady`; it does not automatically publish, release, deploy, merge, or delete branches.

This distinction prevents a valid response from being mistaken for valid CI evidence, and prevents valid CI evidence from being mistaken for authorization to execute model-proposed actions.

## ADP turn composition

`ServerAppAutonomousDevelopmentHost` now composes:

- the persistent Execution task coordinator;
- the CiAi initial evidence-to-lifecycle coordinator;
- one configured HeadlessAi turn coordinator;
- the host-owned operation policy/executor; and
- the durable human approval queue.

The persistent task coordinator and evidence lifecycle coordinator must share the **same** `JsonlWorkTaskRepairAttemptJournal` object instance. Create the journal once, then inject that instance into both components. Separate instances opened against the same path do not share the in-memory journal view.

### Authenticated producer handoff and authoritative lifecycle

The workflow-evidence handoff is now a real component path, not a direct host-side packet fabrication path:

1. `ServerAppCiAiEvidenceHost.AcceptPublishedEvidenceAsync` accepts the exact `ciai.workflow-evidence` artifact-ready notice through a request-scoped `ICiAiArtifactNoticeAuthenticator`. The ingress validates it against the persisted dispatch mapping and durable receipt ledger.
2. `CiAiArtifactRetrievalCoordinator` retrieves the immutable packet through the host-supplied `ICiAiArtifactTransport`; size, expiry, media type, and SHA-256 are checked before the packet is consumed.
3. ServerApp independently observes the exact provider run, downloads the provenance and test-results artifacts using the provider event/head SHA, reads the protected workflow definition at the mapped workflow-definition SHA, and calls Execution's initial acceptance service. The producer packet is not trusted merely because its notice was authenticated.
4. The host also parses the exact TRX payload through CiAi's report contract and creates an Execution-owned `CiAiHostObservedSourceArtifactBinding` from the provider artifact, accepted packet, observed job, and extracted TRX bytes.
5. `ServerAppAutonomousDevelopmentHost.ApplyAuthoritativeWorkflowEvidence` rebinds the accepted initial packet to the persisted task lease and mapping, appends the exact packet digest to the durable repair-attempt journal, and delegates the decision to Execution's deterministic lifecycle policy.

Only the authoritative packet can create `ReviewReady`, `RepairRequired`, `Blocked`, or CODE RED. Test-results reports, model output, and caller-supplied verdicts cannot create or alter those states.

The provider event/head SHA and trusted workflow-definition SHA are distinct. Both provider artifact downloads use the exact event/head SHA; the workflow definition is checked separately against the protected revision in the dispatch mapping.

### Separate diagnostic report handoff

The `ciai.test-results` report is a second, separate artifact-ready notice. `ServerAppCiAiEvidenceHost.AcceptPublishedDiagnosticReportAsync` authenticates and retrieves it through the same receipt and transport boundaries, then compares the exact report bytes to the host's independently parsed report from the verified TRX archive. A producer report that differs from the provider artifact is rejected.

`ServerAppAutonomousDevelopmentHost.ProcessCiAiDiagnosticReportAsync` accepts only that verified report artifact together with the host-created source-artifact binding. It consumes the report through `PersistentWorkTaskCoordinator.ConsumeCiAiDiagnosticReport` and calls `ExecutionAgentTurnOrchestrator.InvokeRepairAndRouteAsync`. That path requires the task already be `RepairRequired` and verifies the report's exact candidate, run/attempt, source-artifact identity, and authoritative workflow-evidence digest before invoking HeadlessAi.

The report is diagnostic context only. It cannot satisfy a required check, declare a successful build, authorize a repair, or bypass the initial lifecycle gate. HeadlessAi's proposed operations still pass through the host's closed capability vocabulary, policy, and human-approval queue.

### Dispatch identity and idempotency

Both producer enqueuers preserve the original request ID and operation ID from the persisted dispatch mapping. The base dispatch idempotency key is deterministically scoped by exact request ID, operation ID, and artifact capability, so `ciai.workflow-evidence` and `ciai.test-results` receive distinct, stable receipt keys for the same dispatch. Execution recomputes and validates those keys; they are not synthesized from run IDs or report hashes.

### Remaining live-host boundary

These are component and contract-tested handoff paths, not a claim of an operational autonomous pipeline. The current CLI is not yet an ASP.NET web host; authenticated notice routes and approval routes are not publicly listening until a real web host maps them with configured request-scoped authenticators and an `IHumanApprovalQueueAuthorizer`. Concrete GitHub API credentials, artifact storage/transport credentials, durable production composition, and the end-to-end red → repair → green cycle still require live integration and proof. No provider identity or credential system is assumed, and no autonomous publish, release, deployment, or branch deletion is enabled.
