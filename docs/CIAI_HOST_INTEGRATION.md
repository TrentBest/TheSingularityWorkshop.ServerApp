# CiAi host integration boundary

**Status:** Source-implemented host primitives; end-to-end ADP integration incomplete  
**Owner:** ServerApp for host authentication, persistence, and admission; CiAi for evidence production; FSM_Execution for task lifecycle; Profiles for provider-neutral identity mapping.

## What is implemented

The current ServerApp `development` checkpoint [`8a39468a`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/8a39468a8a468a39223c43e8116fa6ba9bce1e79) passed exact-head ServerApp CI [#1335](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49189342989). This is a documentation/evidence-refresh checkpoint; it does not add the missing provider-observation or evidence-acceptance implementation described below. The latest coordinated StoryBuilder `development` checkpoint [`a6c9858c`](https://github.com/TrentBest/StoryBuilder/commit/a6c9858c245e2c54bbfce60bf6f704481ad54f67) passed Pages artifact build [#1027](https://github.com/TrentBest/StoryBuilder/actions/runs/49191964136), including static experience assembly/upload and CiAi repository/progress validation, and .NET/browser validation [#2292](https://github.com/TrentBest/StoryBuilder/actions/runs/49191964255). StoryBuilder's deployment gate and deploy job were skipped because the canonical two-branch policy is not satisfied. The latest ServerApp Pages artifact remains earlier run [#94](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49180830261), whose manifest/provenance validation, Jazz Hands stamping, Chromium browser acceptance, and static artifact upload passed while deployment was skipped. These are validated tests and artifacts, not a public ServerApp deployment or production ADP operation.

- **Human and producer authentication are distinct.** `ServerAppOidcAuthenticationExtensions` registers separate JWT bearer schemes with explicit HTTPS authority/audience settings, signed-token and lifetime validation, and validated issuer/subject claims. Human read and decide scopes are separate. The producer authenticator additionally requires the configured issuer, subject, repository claim, and producer scope before returning the host-registered sender identity.
- **Human identity is resolved through Profiles.** The resolver accepts only an authenticated human scheme principal and maps its validated issuer/subject pair through `IProfileExternalIdentityBindingStore` to a stable `ProfileId`. Authorization then checks the configured approver ProfileId, repository allowlist, and separate read/decision scopes.
- **The HTTP boundary is composed into an executable loopback host.** `ServerApp.Host` registers the actual human/producer JWT bearer schemes, Profiles identity binding, durable JSONL dispatch-mapping and notice-receipt journals, and the producer-only endpoint. It runs `UseAuthentication` and `UseAuthorization`, exposes only `/health/live` and `/api/serverapp/ciai/artifact-notices`, and binds only to a numeric loopback address. `ServerAppHostOptions` rejects wildcard/external addresses, non-absolute journal paths, and a shared mapping/receipt path. Exact-head CI [#1293](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49150188788) built the executable and passed the loopback host configuration contract. The in-memory TestServer middleware test [#1276](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49149613630) uses deterministic test authentication; the executable's JWT schemes have not yet been exercised against a configured production IdP or remote HTTPS listener.
- **CiAi notices are bound to host-owned dispatch state.** `ServerAppCiAiArtifactNoticeReceiver` receives bounded exact UTF-8 JSON, authenticates the producer independently of the body, requires a persisted dispatch mapping and exact provider run/attempt binding, and validates request/operation/repository/candidate/trusted-workflow identity, capability, recipient, origin, URL credential exclusion, size, SHA-256 metadata, validity window, and stable idempotency/notice identities.
- **Receipt is durable but deliberately provisional.** The receiver stores the exact notice body in the Execution JSONL receipt ledger and returns `pending-independent-verification`. Exact retries return the original receipt; changed payloads conflict. The receipt does not mean artifact bytes were downloaded, provider jobs were independently observed, evidence was accepted, or a task changed state.

## CI contract coverage

The host authentication and notice-receipt contracts passed exact-head CI [#1235](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49143501523). The mapped producer-only HTTP route and its direct handler/authorization-metadata contract then passed exact-head CI [#1251](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49147786807). The combined checks cover:

- The separate authentication contract suite covers six OIDC policy cases: explicit settings and allowlists; distinct strict bearer schemes; exact producer issuer/subject/repository/scope; replacement of untrusted reserved claims; provider-qualified human ProfileId resolution; and separate read/decision authorization.
- The CiAi host contract program contains twelve test cases: bounded direct HTTP endpoint behavior; nine notice-receiver identity, persistence, idempotency, and rejection behaviors; full in-memory authentication/authorization middleware traversal; and loopback host configuration with distinct durable journal paths.

The middleware contract uses a deterministic test authentication handler. The executable host registers the real JWT bearer schemes, but no production identity provider has been configured or exercised, and the loopback-only host is not remotely reachable. These checks do not constitute public HTTPS ingress, independent provider-run/job observation, or artifact verification.

## Pinned CiAi composition inventory

The ServerApp CI dependency pin for CiAi is `37fe7505e4f2e54df7a54926a86d4179f0fbe01e`. That source already provides the read-only provider primitives ServerApp should compose rather than reimplement:

- `GitHubActionsWorkflowRunCollector` discovers runs for an exact repository/commit and preserves run-attempt identity, workflow path/ref, status, conclusion, pagination completeness, and provider-returned pull-request identities.
- `GitHubActionsWorkflowJobCollector` observes jobs and steps for one explicit run attempt and rejects mismatched run/attempt identities, duplicate job IDs, and incomplete pagination.
- `GitHubActionsArtifactCollector` selects a uniquely named artifact from the exact run, verifies provider metadata and archive digest/size, and downloads the bounded archive.
- `CiWorkflowProvenanceArtifactReader` validates the downloaded provenance archive against independently supplied provider run, attempt, repository, candidate, workflow, event, and checkout identities.
- `CiWorkflowDefinitionTrustPolicy` compares workflow bytes at the observed revision with bytes at a host-approved protected revision. Its inputs must come from host control-plane policy, never from the callback notice or artifact alone.
- `GitHubActionsWorkflowEvidenceCollector` independently retrieves workflow/job-log evidence and derives the checked-out revision from provider logs.
- `CiWorkflowEvidencePacket` and `CiWorkflowEvidencePacketV2` compose the run, job, provenance, trust, and host-registered required-check observations into exact-run evidence.

**Composition gap:** these primitives exist in the pinned CiAi source, but the current ServerApp host does not yet orchestrate them into a durable evidence-acceptance ledger or approval/Execution transition. A direct source audit of `src/ServerApp.CiAi` confirms that the project currently contains only `ServerAppCiAiArtifactNoticeReceiver` and `ServerAppCiAiArtifactNoticeEndpoint`; the contract suite exercises twelve receipt/host-boundary cases. No run/job/artifact collector is constructed or called by this project, no `CiWorkflowObserverProfile` is loaded by ServerApp, and no provider-evidence transport or acceptance-stage journal is registered. The gap is therefore an implementation gap, not merely missing production credentials. The current endpoint stops at a durable provisional notice receipt. The next implementation slice is a ServerApp-owned coordinator that loads the pre-dispatch mapping and protected observer profile, performs the provider observations and artifact-byte verification, records each stage with replay-safe identity, and produces a non-actionable evidence decision until the Profiles-backed human approval and FSM_Execution handoff are separately committed. Keep provider access behind injected host-owned transport/credential configuration; do not make the static Pages client a provider proxy.

## Remaining implementation gates

1. **Production HTTPS ingress and real identity-provider acceptance:** the loopback executable is composed and CI-verified. Still required: owner-approved identity-provider metadata and claims, real JWT bearer exchange/validation, HTTPS termination, remote listener exposure, reverse-proxy/trust configuration, and network-level integration tests. The current executable intentionally rejects non-loopback binding.
2. **Independent provider observation:** collect run and attempt metadata, jobs, and the trusted dispatch marker from the provider using the exact run/attempt. Do not derive this binding from the callback notice.
3. **Artifact acquisition and verification:** retrieve only from the pre-registered origin under redirect, timeout, byte, and media-type bounds; verify downloaded bytes against the manifest digest; validate the evidence schema and trusted workflow provenance.
4. **Evidence acceptance:** persist provider observations and artifact-verification outcomes as separate durable records with idempotency, replay, and conflict semantics. A notice receipt alone must remain non-actionable.
5. **Human approval:** resolve a human through the Profiles mapping, enforce the configured ProfileId/repository/scope policy, and persist a decision receipt bound to the exact candidate and evidence revision.
6. **Execution lifecycle:** transition the intended Execution task only after all required evidence and approval gates pass. Define restart/replay reconciliation and ambiguous-commit behavior before claiming operational handoff.

## Ownership and dependency pins

- **CiAi** owns workflow/evidence production and its notice/manifest contracts.
- **FSM_Execution** owns task lifecycle, dispatch mapping, run binding, and receipt-ledger contracts.
- **Profiles** owns provider-neutral profile identity and external-identity mapping; it does not authenticate or authorize principals.
- **ServerApp** owns listener configuration, OIDC settings, host allowlists, durable host persistence, authorization, evidence admission, and operational consequences.
- **StoryBuilder** owns visitor continuity and experience coordination, not technical implementation or status claims.

The current ServerApp CI workflow pins FSM_Execution at `9907f158b6fa38ab7556bbbc373a0b4097ae53c`, Profiles at `dedbaf512fadc62c514863bff7fa308892de7d07`, and CiAi at `37fe7505e4f2e54df7a54926a86d4179f0fbe01e`. These pins are tested as repository source inputs; do not substitute stale PR donor dependencies without an explicit contract comparison.

## Non-claims

No configured production identity provider, composed/exposed production HTTP listener, real JWT-backed network acceptance, independent provider-job observer, downloaded artifact verification, accepted workflow evidence, human approval queue, complete ADP task transition, distributed ingress lock, or active-role restart recovery is claimed. GitHub Pages is a static visitor experience and is not a ServerApp host.

The stale approval/OIDC donor branches and PR #24 are reference material only. Reconcile individual contracts against the pinned dependencies; do not merge either donor wholesale.
