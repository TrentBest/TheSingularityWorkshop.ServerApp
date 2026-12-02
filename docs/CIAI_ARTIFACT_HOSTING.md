# CiAi Artifact Hosting in ServerApp

## Purpose

ServerApp is the host boundary for CiAi's authenticated artifact transfer and authoritative workflow-evidence lifecycle. The browser-facing WebApp remains an independent Experience host; it is not the artifact store or the privileged CiAi receiver.

The current implementation is a composable ASP.NET Core host adapter. It does not start a listener, issue credentials, or deploy itself.

## HTTP contract

The route extensions are implemented in FSM_Execution and composed by `ServerAppCiAiArtifactRuntime`.

| Method | Route | Required scope | Purpose |
|---|---|---|---|
| POST | `/api/v1/integrations/ciai/artifacts/{requestId}` | `ciai.artifacts.write` | Upload exact canonical JSON bytes for an active persisted dispatch |
| GET | `/api/v1/integrations/ciai/artifacts/{requestId}/{artifactId}` | `ciai.artifacts.read` | Retrieve the immutable object for the configured receiver while the dispatch remains active |
| POST | `/api/v1/integrations/ciai/artifact-ready` | `ciai.artifacts.notice` | Authenticate the producer notice, independently verify evidence, and apply it to the mapped task lifecycle |

Uploads are bounded to one MiB; notice bodies are bounded to 64 KiB. Both paths reject empty or oversized bodies. Artifact storage and retrieval require the exact active request mapping. Upload additionally requires the authenticated identity to equal the mapping's registered provider identity. Retrieval additionally requires the configured receiver identity.

## Artifact identity and persistence

ServerApp reuses FSM_Execution's `FileSystemQuarantinedSupportingArtifactStore`, an immutable content-addressed store that verifies SHA-256 on write and read.

Two identities are intentionally distinct:

- `artifactId` is the SHA-256 identity of a request-bound storage envelope. The envelope contains the exact request ID and original payload bytes, so an object uploaded for one request cannot be substituted under another request's URL.
- `digest` is the SHA-256 of the exact canonical JSON payload. CiAi's receiver verifies this digest after retrieving and unwrapping the payload.

The manifest carries the payload digest, size, HTTPS retrieval URI, creation time, expiry, capability identity, and exact dispatch/run lineage. The server derives expiry from the persisted request mapping; producer-supplied metadata cannot extend the request lifetime. The storage coordinator is bound to one configured HTTPS public origin and rejects mappings for any other origin; retrieval URLs are built from that configured origin, never from the incoming Host header.

**Retention limitation:** expired mappings deny further retrieval, but the underlying content-addressed files are not automatically garbage-collected yet. The host must protect the storage directory and provide an explicit retention/cleanup policy before long-running production use.

## Authentication boundary

`ClaimsPrincipalCiAiArtifactAuthenticator` adapts an already-authenticated ASP.NET Core principal to the notice and artifact-storage contracts. It reads:

- `ciai_identity`: the host-registered logical identity
- `scope`: the token's space-delimited scopes

The host configures an allowlist mapping identities to permitted scopes. For example, a producer identity can receive `ciai.artifacts.write` and `ciai.artifacts.notice`, while the receiver identity receives `ciai.artifacts.read`.

This adapter does **not** parse or validate JWTs. The host's authentication middleware must validate signature, issuer, audience, expiry, and the configured claim mapping before the adapter is called. Do not accept identity or scope from arbitrary request headers.

No credentials are stored in source. Producer upload credentials, receiver retrieval credentials, and GitHub Actions read credentials are separate host-supplied providers.

## Transport behavior

- CiAi's `HttpCiAiArtifactPublisher` implements both workflow-evidence and test-results publisher interfaces. It uploads the exact canonical bytes, rejects redirects, and validates the upload receipt against the exact request, object ID, payload digest, size, HTTPS origin/path, and expiry.
- Use `HttpCiAiArtifactPublisher.CreateHttpClient()` or an equivalently hardened host-owned client with redirects, proxy routing, and cookies disabled.
- FSM_Execution's `PinnedHttpsCiAiArtifactTransport` resolves only registered HTTPS origins, pins the connection to the validated address, rejects unsafe DNS results, disables redirects/proxies, and can obtain a short-lived receiver token from `ICiAiArtifactRetrievalCredentialProvider`.
- GitHub provider observation and artifact-archive retrieval use separate read credentials and the existing GitHub Actions observer/downloader contracts.

## ServerApp composition

`ServerAppCiAiArtifactRuntime` composes:

1. the durable content-addressed store,
2. `CiAiArtifactStorageCoordinator`,
3. the pinned HTTPS retrieval transport,
4. the artifact upload/retrieval routes, and
5. the authoritative workflow-evidence ingress route when the evidence and autonomous-development hosts are supplied.

The first raWWar pilot profile is `CiWorkflowObserverProfile.RaWWar`, matching `.github/workflows/build.yml`, its exact provenance/test artifact names, and the `build-and-contracts` required job.

The runtime expects the caller to provide the request-mapping journal, authenticated principal policy, receiver credential provider, evidence host, autonomous-development host, and maximum repair duration. The listener's HTTPS certificate and public origin remain host configuration. The current `JsonlCiAiRequestTaskMappingJournal` is explicitly single-process; operate one ServerApp instance for this journal or replace it with a cross-process transactional store before horizontal scaling.

`ServerAppCiAiDispatchMappingFactory` builds the immutable mapping from a trusted observer profile, including the exact candidate resolution/checkout step names, artifact template, workflow definition SHA, and independently observed protected-branch event SHA. `ServerAppCiAiDispatchHost` persists the intent before dispatch, requires the `AuthorizedGitHubActionsCiAiWorkflowDispatcher` wrapper (which consumes one-shot human authorization immediately before the POST), and reconciles the result using `ExecutionCiAiDispatchRunObserver`, the exact run/attempt marker artifact, and `CiAiDispatchRunReconciler`. An existing intent is never blindly resubmitted.

The raWWar build workflow now accepts the exact CiAi dispatch inputs, re-resolves the isolated candidate branch to the requested SHA, checks out and verifies that exact SHA, and emits the unnumbered `execution.ciai-dispatch-marker` artifact. Its marker artifact name and entry path match the Execution observer's default profile. After the PR is merged, set the repository variable `CIAI_APPROVED_WORKFLOW_SHA` to the exact approved `development` workflow commit before relying on the auxiliary `ciai-evidence.yml` observer.

## Still required before a live ADP service

- A running ServerApp ASP.NET Core process/listener mapped to the public HTTPS artifact origin.
- Production JWT issuer/audience/signing validation and scoped producer/receiver identity configuration.
- A receiver retrieval credential provider and producer-side upload credential provider.
- A GitHub App or equivalent read-only credential for exact run/job/artifact/workflow observation; workflow-dispatch credentials are a separate, higher-authority capability.
- Durable request/task/lease creation and exact protected-workflow dispatch composition.
- A protected storage directory, capacity monitoring, and artifact retention/garbage collection.
- HeadlessAi endpoint credentials, explicit operation allowlists, and human-approval policy for repair execution.

No merge, package publication, release, branch deletion, or deployment is implied by this implementation.
