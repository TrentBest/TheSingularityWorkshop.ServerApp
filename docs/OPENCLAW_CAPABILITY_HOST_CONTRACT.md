# OpenClaw capability-host contract

**Status:** Contract proposal; not an implemented endpoint or authentication scheme.  
**Owner:** ServerApp  
**Consumer:** OpenClaw Gateway adapter  
**First target:** Read-only destination discovery, pending a SURPS-approved discovery projection.

## 1. Authority boundary

ServerApp is the trusted capability host. OpenClaw is the agent-runtime and transport/orchestration side. Hermit is the embodied companion and visitor-facing guide. The Workshop domain that owns a capability remains authoritative for its semantics and domain state.

The model may propose an action and bounded input. It cannot choose its authenticated principal, grant itself a scope, register a destination, override an artifact revision, authorize an invocation, or mint execution evidence.

Human OIDC, CiAi producer OIDC, and OpenClaw Gateway service-principal OIDC are separate trust domains. Profiles and Hermit relationship/preferences are not authentication or authorization.

## 2. Proposed v1 request

The request is deliberately small and versioned. `contractVersion` is a JSON string (`"1"`) to match the existing OpenClaw adapter wire format:

~~~json
{
  "contractVersion": "1",
  "capabilityId": "destination.discovery.read",
  "input": {
    "destinationId": "surps.shop"
  }
}
~~~

Rules:

- The HTTP route, method, maximum body size, and content type are fixed by host configuration and will be specified with the implementation.
- The host rejects unknown top-level fields, unsupported contract versions, unknown capability IDs, malformed input, and values outside the registered schema.
- The request never carries issuer, subject, role, scope, repository, artifact URL, commit, digest, or authorization decision.
- The host derives the Gateway principal only from the dedicated validated bearer scheme and maps exact issuer + subject to fixed host policy.
- Every invocation is independently authorized. Authentication alone is not authorization.

## 3. Immutable destination registration

Destination registrations are host-owned configuration, not request data and not a caller-authored registry. A registration binds one stable destination ID to:

- canonical owner/repository identity;
- immutable 40-character source commit;
- repository-relative artifact path;
- SHA-256 digest of the exact artifact bytes;
- schema identifier and version;
- owner-approved maturity/status.

The current in-memory resolver validates registration identity and path shape, rejects duplicate IDs, requires explicit approval for Preview/Production maturity, compares artifact SHA-256 using a fixed-time digest comparison, and returns a defensive copy. Hashing and copying are bounded: the default maximum artifact size is 1 MiB, a host may select a smaller or larger bound, and the hard ceiling is 16 MiB. Oversized input is rejected before hashing or copying. This is a local resolver primitive, not artifact retrieval, schema validation, persistence, revocation, or an endpoint.

The resolver returns only an exact registered tuple. Unknown IDs, malformed tuples, stale/revoked registrations, or digest mismatch fail closed. Callers cannot supply a replacement URL, revision, path, digest, or schema.

No SURPS registration should be added until SURPS confirms its canonical machine-readable discovery projection. The current shop brief, generated game-store catalogue, experience-books schema, and Economy integration document are distinct inputs and must not be relabeled as one another. A deterministic fixture may be used in contract tests only; it is not a production destination.

## 4. Proposed response envelope

The host returns a structured outcome with a stable contract version and correlation identifier. The exact wire schema is to be frozen alongside the endpoint implementation.

| Outcome | Meaning |
|---|---|
| succeeded | Host authorized and completed the bounded capability. Includes a host-issued evidence reference. |
| denied | Principal or policy did not authorize the request. Does not disclose private policy details. |
| unknown_capability | Capability ID is not registered. |
| invalid_input | Input failed the registered capability schema or bounds. |
| cancelled | Host cancelled the bounded operation. |
| timed_out | Host execution exceeded its configured deadline. |
| failed | Host execution failed; includes a safe error category, not secrets or stack traces. |

OpenClaw preserves the host outcome and evidence reference verbatim. It must not transform a denial into success, infer missing evidence, or manufacture an evidence ID. A success without a resolvable host evidence reference is invalid.

## 5. Evidence and replay

Invocation evidence is separate from destination registration. Before a durable receipt journal is implemented, ServerApp must specify:

- exact replay/idempotency key and its principal/destination scope;
- canonical request digest;
- duplicate-identical versus duplicate-conflicting behavior;
- append and flush semantics;
- crash recovery and ambiguous-commit behavior;
- retention and privacy boundaries.

The CiAi evidence-admission ledger is not a generic invocation ledger and must not be reused for this purpose. The first proof may use a bounded in-process evidence record only if its non-durable status is explicit; it must not be described as durable audit evidence.

## 6. Service-principal configuration gate

A future Gateway scheme requires explicit owner-supplied settings for HTTPS authority/issuer, audience, exact subject, required narrow scope, and allowed destination IDs. It must validate issuer, audience, signature, lifetime, exact subject, and scope; the host maps the validated identity to fixed configuration.

The scheme must be distinct from Human and CiAi producer schemes. Missing or invalid settings fail closed before the listener is exposed. No issuer, audience, subject, scope, client secret, or credential is guessed or committed. No request field or LLM output can select these values.

## 7. First acceptance slice

The first end-to-end proof is one read-only destination-discovery capability, once the destination owner confirms the artifact:

1. A real OpenClaw Gateway request reaches the configured ServerApp host.
2. The host authenticates the registered Gateway service principal.
3. The host resolves the immutable destination registration and validates its artifact digest/schema.
4. The host authorizes the exact capability and returns the pinned projection with host-owned evidence.
5. A second request using an unknown or unauthorized capability is denied by the host.
6. The trace identifies exact OpenClaw, ServerApp, and destination source revisions.

The test fixture is explicitly test-only. No production claim is made until the real host path is exercised.

## 8. Explicit exclusions

This first slice does not implement arbitrary shell/command execution, generic event or aggregate storage, checkout/payment, profile disclosure, account linking, mutable domain state, StoryBuilder narrative authority, or a universal gateway. Cross-destination visitor handoff and continuity remain a later host-owned contract: destination-scoped short-lived session handoff, consent, CAS continuity persistence, pinned destination/scene manifests, and approved return semantics must be designed separately.

## 9. Coordination gates

- **ServerApp #31:** host contract, identity, immutable registry, evidence and host tests.
- **OpenClaw #1 and #4:** consumer adapter and judge-facing positive/denied walkthrough.
- **SURPS #18:** canonical machine-readable shop discovery projection and digest/schema ownership.
- **Hermit #23:** embodied companion and existing provider-neutral capability catalog/dispatcher.
- **StoryBuilder #71:** authored scene/beat continuity; narrative authority remains StoryBuilder-owned.

No endpoint, production registration, new OIDC scheme, Pages deployment, package release, or master change is implied by this proposal.
