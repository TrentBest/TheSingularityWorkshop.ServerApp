# CiAi host integration boundary

**Status:** Source-implemented host primitives; end-to-end ADP integration incomplete  
**Owner:** ServerApp for host authentication, persistence, and admission; CiAi for evidence production; FSM_Execution for task lifecycle; Profiles for provider-neutral identity mapping.

## What is implemented

At development revision [`437d5ff5`](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/commit/437d5ff58da809a7d5f4c071b0dc0fcb41be63de), exact-head ServerApp CI [#1257](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49148027852) passed the host-authentication, Profiles identity-resolution, CiAi notice-receipt, producer-only HTTP route/handler, and existing Core, Economy, DataWarehouse, FileStore, and Execution-host contract suites. The dedicated authentication/receipt baseline [#1235](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49143501523) and first mapped-route verification [#1251](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49147786807) remain the earlier focused evidence checkpoints.

- **Human and producer authentication are distinct.** `ServerAppOidcAuthenticationExtensions` registers separate JWT bearer schemes with explicit HTTPS authority/audience settings, signed-token and lifetime validation, and validated issuer/subject claims. Human read and decide scopes are separate. The producer authenticator additionally requires the configured issuer, subject, repository claim, and producer scope before returning the host-registered sender identity.
- **Human identity is resolved through Profiles.** The resolver accepts only an authenticated human scheme principal and maps its validated issuer/subject pair through `IProfileExternalIdentityBindingStore` to a stable `ProfileId`. Authorization then checks the configured approver ProfileId, repository allowlist, and separate read/decision scopes.
- **The HTTP boundary is now source-mapped.** `ServerAppCiAiArtifactNoticeEndpoint.MapServerAppCiAiArtifactNoticeReceiver` maps `/api/serverapp/ciai/artifact-notices`, requires the dedicated producer bearer scheme, accepts only UTF-8 JSON, caps streamed bodies at 64 KiB, and returns 202 for a durable receipt, 200 for an exact retry, and 409 for an identity/payload conflict. Authentication, malformed data, and size/media-type failures remain non-success responses. The route mapping and direct handler/authorization-metadata contract pass exact-head ServerApp CI [#1251](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49147786807). It is not yet composed into a production listener or exercised through the full authentication/authorization middleware pipeline.
- **CiAi notices are bound to host-owned dispatch state.** `ServerAppCiAiArtifactNoticeReceiver` receives bounded exact UTF-8 JSON, authenticates the producer independently of the body, requires a persisted dispatch mapping and exact provider run/attempt binding, and validates request/operation/repository/candidate/trusted-workflow identity, capability, recipient, origin, URL credential exclusion, size, SHA-256 metadata, validity window, and stable idempotency/notice identities.
- **Receipt is durable but deliberately provisional.** The receiver stores the exact notice body in the Execution JSONL receipt ledger and returns `pending-independent-verification`. Exact retries return the original receipt; changed payloads conflict. The receipt does not mean artifact bytes were downloaded, provider jobs were independently observed, evidence was accepted, or a task changed state.

## CI contract coverage

The host authentication and notice-receipt contracts passed exact-head CI [#1235](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49143501523). The mapped producer-only HTTP route and its direct handler/authorization-metadata contract then passed exact-head CI [#1251](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/actions/runs/49147786807). The combined checks cover:

- Six OIDC/authentication checks: explicit settings and allowlists; separate strict bearer schemes; exact producer issuer/subject/repository/scope; replacement of untrusted reserved claims; provider-qualified human ProfileId resolution; and separate read/decision authorization.
- One HTTP endpoint check: producer-scheme authorization metadata, bounded UTF-8 JSON body handling, accepted/duplicate/conflict statuses, and content-type/oversize/malformed rejection.
- Nine CiAi notice checks: authenticated run-bound durable receipt; exact retry idempotency; changed-payload conflict; unregistered producer rejection; dispatch/repository/source/run/origin mismatch rejection; credential-bearing retrieval URL rejection; size/expiry rejection; unbound-dispatch rejection; and duplicate JSON property rejection.

These are contract tests against the host integration. The HTTP test invokes the mapped endpoint delegate directly and inspects its authorization metadata; it does not run the full authentication/authorization middleware pipeline. They do not constitute a live identity-provider exchange or network-host acceptance test.

## Remaining implementation gates

1. **Production HTTP host composition:** the source now provides `MapServerAppCiAiArtifactNoticeReceiver`, a producer-scheme-protected route mapping with JSON/UTF-8 enforcement, a 64 KiB streaming body bound, and explicit accepted/duplicate/conflict/rejection status codes. The contract test inspects the producer authorization metadata and invokes the endpoint handler directly. Still required: compose it into a real host, execute through the authentication/authorization middleware pipeline, configure HTTPS/listener exposure and production dependencies, and run network-level integration tests. No production listener is wired.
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

No configured production identity provider, composed/exposed production HTTP listener, full middleware-pipeline acceptance, independent provider-job observer, downloaded artifact verification, accepted workflow evidence, human approval queue, complete ADP task transition, distributed ingress lock, or active-role restart recovery is claimed. GitHub Pages is a static visitor experience and is not a ServerApp host.

The stale approval/OIDC donor branches and PR #24 are reference material only. Reconcile individual contracts against the pinned dependencies; do not merge either donor wholesale.
