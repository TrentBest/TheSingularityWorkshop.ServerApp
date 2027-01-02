# ServerApp Security Gauntlet and SURPS

**Status:** security programme and adversarial test plan; implementation and verification status must be recorded per exact revision. This document does not claim that ServerApp is unhackable or production-certified.

## Mission

The ServerApp Security Gauntlet is an authorized, repeatable red-team/blue-team programme for ServerApp and its pinned Workshop dependencies. It turns each security claim into:

1. a threat model and explicit trust assumptions;
2. a reproducible attack fixture against an isolated test host;
3. a positive control showing the attack works against a deliberately vulnerable reference;
4. a ServerApp invariant and expected fail-closed outcome;
5. automated regression coverage and retained evidence;
6. a documented residual-risk statement.

SURPS is the visitor-facing Singularity Workshop experience built from these verified scenarios. Each episode teaches the exploit mechanism, lets a visitor attempt a bounded simulation, shows the defensive boundary, and exposes the evidence. SURPS is not a live penetration-testing service and must not provide an unrestricted attack surface.

## Safety and authorization boundary

- Test only this repository, pinned Workshop test fixtures, and systems for which the owner has explicit written authorization.
- Run active probes against disposable local/test hosts, synthetic identities, synthetic data, and isolated provider simulators. Never point fuzzers, load generators, credential tests, or exploit payloads at third-party services or production systems.
- Do not use real credentials, production tokens, personal data, destructive payloads, persistence mechanisms, stealth, or lateral-movement tooling.
- Keep host listeners loopback-only. No public listener, deployment, production credential, branch cleanup, release, or NuGet publication is authorized by this programme.
- A SURPS visitor interacts with a deterministic simulation or a disposable sandbox, never the owner's live host.
- Stop a test immediately if its scope, target, resource budget, or expected side effects become uncertain.

## Threat model

### Assets

- Host identity and authorization policy.
- Persisted dispatch mappings and exact provider run bindings.
- Immutable workflow trust baseline and workflow-definition bytes.
- Artifact notice receipts, downloaded artifacts, evidence packets, and admission records.
- Human approval decisions and their exact packet digests.
- FSM_Execution task state and the host's role/runtime lifecycle.
- Provider credentials, durable journals, audit evidence, and availability.

### Adversaries

- Malicious or compromised artifact producer.
- Authenticated but over-privileged or mis-scoped caller.
- Unauthenticated network caller.
- Compromised provider workflow or artifact content.
- Replay, race, or confused-deputy attacker.
- Malformed-input attacker attempting parser, archive, resource, or persistence exhaustion.
- Local attacker with filesystem or process access. This is a separate, stronger threat class; application-level request validation does not defend a host whose journal files or process memory are already controlled.

### Trust assumptions to state, not hide

- The host's configured trust baseline, identity-provider configuration, and filesystem permissions are provisioned correctly.
- Cryptographic primitives and the runtime are not compromised.
- The host and its durable storage are not already under attacker control.
- A SHA-256 digest establishes byte identity, not publisher authenticity. Authenticity comes from the independently approved trust baseline and authenticated identity/dispatch chain.
- A single-process JSONL journal is not a distributed transaction system. Cross-process safety requires a separately designed locking or storage contract.

## Security properties and attack catalogue

Each scenario below is a test target, not a statement that every case is already implemented or defeated.

| ID | Attack / exploit lesson | Required invariant and proof |
|---|---|---|
| SG-01 | Forged or replayed artifact-ready notice | A notice is only a wake-up signal. It cannot create a dispatch, run binding, trust baseline, or approval. Exact receipt identity and payload digest remain bound. |
| SG-02 | Confused deputy: attacker supplies another repository, ref, SHA, run, or artifact URL | Provider requests are derived from persisted host mapping and exact run binding, never from untrusted notice fields. |
| SG-03 | Workflow substitution / mutable-branch race | Workflow bytes are fetched at immutable commit SHAs, bound to repository/path/SHA, and compared with the host-approved protected revision. |
| SG-04 | OIDC claim confusion, audience/issuer/subject mix-up, role escalation | Identity validation and authorization are separate. Read, stage, decide, and apply permissions are distinct; request parameters cannot grant a scope. |
| SG-05 | Approval substitution or time-of-check/time-of-use race | Approval binds the exact canonical packet digest, task identity, and approver. Apply rechecks the durable approval and current trust policy. |
| SG-06 | Duplicate JSON properties, ambiguous encodings, parser differential | Reject duplicate or ambiguous security-critical fields before persistence or authorization. All components agree on one canonical interpretation. |
| SG-07 | Redirect, SSRF, path traversal, or credential exfiltration | Provider access is allowlisted and read-scoped; redirects and unsafe paths are rejected; no user-supplied URL becomes an unrestricted fetch target. |
| SG-08 | ZIP slip, archive bomb, excessive entry count, decompression exhaustion | Enforce compressed bytes, expanded bytes, entry count, per-entry bytes, path rules, and processing time before admission. |
| SG-09 | Journal truncation, tampering, illegal state transition, replay | Durable records validate schema, digest, monotonic timestamps, legal transitions, and terminal-state immutability. Corruption fails closed and is observable. |
| SG-10 | Concurrent duplicate workers or crash between admission and journal update | One serialized/claimed processing path is defined; exact admission is idempotent; recovery reconciles durable admission before retrying. |
| SG-11 | Resource exhaustion and denial of service | Every input, queue, concurrency level, retry count, timeout, and retained record has a finite configured bound and observable saturation behavior. |
| SG-12 | Arbitrary code or role activation through untrusted bundle/manifest | No arbitrary process, assembly, script, path, or executable-byte loading. Materialization is allowlisted and candidate-scoped; activation follows separate approval/readiness gates. |

## Mathematical and operational bounds

For every untrusted boundary, define a finite budget before enabling it. The following symbols are the minimum vocabulary; concrete values must be chosen from measured host capacity and documented in configuration and tests.

- (B_r): maximum request bytes.
- (B_a): maximum compressed artifact bytes.
- (B_x): maximum total expanded bytes.
- (B_e): maximum bytes per archive entry.
- (N_e): maximum archive entries.
- (R_x): maximum expansion ratio.
- (T_p): maximum parsing/verification wall-clock time.
- (C_w): maximum concurrent workers.
- (Q_w): maximum queued receipts.
- (A_r): maximum automatic retry attempts.
- (T_l): maximum lifetime of a dispatch/run binding.

Required checks include:

- (bytes(request) \le B_r), (bytes(archive) \le B_a).
- (expandedBytes \le B_x), (entryBytes_i \le B_e), and (entryCount \le N_e).
- (expandedBytes \le R_x \times max(1, compressedBytes)).
- Active verification work (\le C_w); queued work (\le Q_w); retries (\le A_r).
- Every stage completes within (T_p) or is cancelled without promoting partial output.
- A dispatch is actionable only while (now \le boundAt + T_l), and only if its exact run identity remains current.

These are resource and time bounds, not a proof against every possible implementation or hardware failure. Tests must exercise the exact boundary values and one-beyond-boundary values. No numeric limit should be invented in documentation before it is configured and justified.

## Evidence model

Every Gauntlet result should record:

- scenario ID and version;
- exact ServerApp commit SHA and dependency pin set;
- test harness and fixture version;
- threat preconditions and trust assumptions;
- attack input digest (never secret payloads);
- expected invariant and observed result;
- positive-control result;
- test timestamp, duration, resource budget, and cancellation outcome;
- relevant test output / CI run URL;
- residual risk and remediation issue.

A green test proves only the stated contract under the tested assumptions and revision. A collection of passing tests is not a universal proof of security. Keep these maturity labels distinct: designed, contract-defined, source-implemented, locally tested, CI-verified, adversarially exercised, independently reviewed, and production-operated.

## Initial ServerApp baseline

The current CiAi boundary already provides useful Gauntlet targets:

- Producer notices are persisted as receipts and explicitly return a pending-independent-verification disposition.
- The notice receiver validates sender, dispatch/run identity, capability, idempotency, artifact origin, digest, size, and time-window metadata.
- Provider staging resolves the persisted dispatch, applies a mandatory host trust baseline before provider access, independently observes the exact run, and re-resolves the dispatch after network I/O.
- Workflow definitions are read by immutable revision and checked against Git blob identity.
- Evidence admission, human approval, and FSM_Execution application are separate boundaries; no producer notice endpoint directly approves evidence or transitions a task.
- The notice verification journal is currently a single-process append-only persistence primitive. It is not yet a background worker, and it does not by itself establish distributed locking or end-to-end automatic verification.

First adversarial finding from source review: the verification journal previously treated a repeat Verified transition as idempotent without checking that the supplied admission ID matched the stored admission, and replay did not enforce the complete state-transition graph. The journal now rejects admission-identity substitution and validates legal replay transitions. Regression coverage checks exact verified replay and changed-admission rejection. This source change still requires exact-head CI confirmation before being called verified.

## Gauntlet execution sequence

1. **Inventory:** map every external input, identity boundary, storage write, network call, and authority transition.
2. **Baseline:** capture exact development SHA, branch inventory, dependency pins, test status, and current security configuration.
3. **Positive control:** reproduce the vulnerability in a deliberately vulnerable, isolated fixture.
4. **Adversarial probe:** run the smallest deterministic attack against the isolated ServerApp contract.
5. **Containment:** assert rejection, bounded resource use, no unauthorized state mutation, and a useful audit record.
6. **Regression:** retain the attack as a deterministic contract test and run it in CI.
7. **Review:** inspect residual risks, race windows, assumptions, and evidence quality.
8. **Publish:** expose the scenario in SURPS only after the underlying test is repeatable and its claims are reviewed.

Do not begin with a broad scanner against a live service. Begin with source-backed contract attacks and isolated harnesses. Add fuzzing only after strict resource and target bounds exist.

## SURPS experience format

Each episode follows the same visitor journey:

1. **The target:** a fictional service and its visible trust boundaries.
2. **The exploit:** a short interactive attempt against the intentionally vulnerable reference.
3. **The reveal:** a visual explanation of the missing invariant (for example, attacker-controlled identity crossing a trust boundary).
4. **The Singularity defence:** the same input meets ServerApp's actual contract boundary.
5. **The proof:** show the invariant, test result, exact commit, and evidence digest.
6. **The debrief:** explain what was prevented, what was merely detected, and what remains out of scope.

Proposed first season:

- **SURPS 01 — The Forged Notice:** replay, changed payload, and dispatch binding.
- **SURPS 02 — The Borrowed Identity:** OIDC issuer/audience/subject and role-scope confusion.
- **SURPS 03 — The Workflow Doppelgänger:** mutable refs, immutable SHA, and provenance substitution.
- **SURPS 04 — The Approval Swap:** packet digest binding and time-of-check/time-of-use.
- **SURPS 05 — The Archive That Ate the Host:** path traversal and decompression/resource budgets.
- **SURPS 06 — The Race in the Journal:** duplicate workers, crash recovery, and append-only state.
- **SURPS 07 — The Untrusted Bundle:** content identity, allowlisted materialization, and candidate isolation.
- **SURPS 08 — The Final Gauntlet:** combine scenarios and publish a revision-bound security evidence report.

Keep the visuals cinematic, but the security result literal: simulated attack paths must be labeled simulated; actual contract results must link to their source revision and CI evidence. Never animate a successful breach when the underlying test only demonstrated a rejected request.

## Immediate implementation backlog

1. Add a threat-boundary inventory for every ServerApp route and host extension.
2. Complete notice verification orchestration with serialized processing, crash-safe reconciliation, and explicit opt-in host registration.
3. Add property-based/fuzz tests for notice JSON, URL/path validation, archive parsing, and journal replay using strict resource caps.
4. Add identity-provider negative contracts for issuer, audience, signature/key rotation, expiry, nonce, subject mapping, and role separation.
5. Add approval race/replay contracts and prove no task mutation on any failed precondition.
6. Add a machine-readable security scenario manifest so CI and SURPS refer to the same scenario IDs and evidence.
7. Add a static evidence viewer only after the source test and CI proof are available; do not represent static Pages as a live security monitor.

## Claim policy

Allowed: “This revision rejects the tested replay with the exact persisted receipt digest under the documented assumptions.”

Not allowed: “ServerApp cannot be hacked,” “all attacks are prevented,” or “mathematically unhackable.”

The commercial proposition is credible assurance: customers can inspect the threat model, reproduce the tests, verify the revision, and see precisely what the system guarantees—and what it does not.
