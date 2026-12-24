# ServerApp local host configuration

**Status:** First executable HTTP composition; loopback-only development host, not a public service.

The host composes the existing ServerApp authentication, Profiles-backed identity binding, durable CiAi dispatch/receipt journals, and producer-only notice endpoint into one ASP.NET Core process. It runs the real authentication and authorization middleware. The in-memory TestServer contract uses deterministic test authentication; this executable uses the configured JWT bearer schemes.

## Safety boundary

- The listener accepts only a numeric loopback address (127.0.0.1 or ::1). Wildcard and external interfaces are rejected.
- The default port is 5080; no public ingress, TLS termination, reverse proxy, firewall rule, or deployment is configured.
- Startup fails closed if the human and producer OIDC settings or durable journal paths are missing or invalid.
- The process exposes only /health/live and /api/serverapp/ciai/artifact-notices. The host registers the railway session registry for trusted in-process composition, but no railway HTTP/WebSocket command or observation route is exposed. It does not expose human approval, provider observation, artifact download, evidence acceptance, or task-transition APIs.
- The notice response remains a durable provisional receipt. It is not proof of provider success or accepted workflow evidence.

## Required configuration

Provide these values through environment variables, a protected configuration provider, or an untracked local settings file. Do not commit live issuer details, credentials, certificates, or secrets.

| Setting | Purpose |
|---|---|
| ServerApp:Hosting:LoopbackAddress | Numeric loopback IP only; defaults to 127.0.0.1. |
| ServerApp:Hosting:Port | Local port; defaults to 5080. |
| ServerApp:CiAi:RequestTaskMappingJournalPath | Absolute path for pre-dispatch request/task mappings. |
| ServerApp:CiAi:NoticeReceiptLedgerPath | Separate absolute path for exact durable notice receipts. |
| ServerApp:CiAi:ReceiverIdentity | Identity expected in the notice recipient and artifact client identity. |
| ServerApp:CiAi:MaximumArtifactBytes | Optional bound from 1 byte through 64 MiB; defaults to 64 MiB. |
| ServerApp:CiAi:ClockSkewSeconds | Optional bound from 0 through 120 seconds; defaults to 30. |
| ServerApp:Railway:SessionDirectory | Optional absolute path for durable railway session seeds and journals; defaults to `data/railway-sessions` under the application base directory. |
| ServerApp:Storage:ProfileIdentityBindingsDirectory | Absolute host-owned path for the durable Profiles external-identity binding directory; relative paths are rejected. |

### Human OIDC policy

Configure distinct HTTPS authority/audience values and explicit authorization scope/allowlist values:

- ServerApp:Authentication:Human:Authority
- ServerApp:Authentication:Human:Audience
- ServerApp:Authentication:Human:ReadScope
- ServerApp:Authentication:Human:DecideScope
- ServerApp:Authentication:Human:AllowedApproverProfileIds:0 (one or more stable ProfileId GUIDs)
- ServerApp:Authentication:Human:AllowedRepositories:0 (one or more canonical owner/name repositories)

### CiAi producer OIDC policy

Configure a distinct HTTPS authority/audience pair and the exact producer identity claims:

- ServerApp:Authentication:CiAiProducer:Authority
- ServerApp:Authentication:CiAiProducer:Audience
- ServerApp:Authentication:CiAiProducer:Issuer
- ServerApp:Authentication:CiAiProducer:Subject
- ServerApp:Authentication:CiAiProducer:Repository
- ServerApp:Authentication:CiAiProducer:RepositoryClaim (optional; defaults to repository)
- ServerApp:Authentication:CiAiProducer:RequiredScope
- ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity

The producer's registered sender identity is distinct from the ServerApp receiver identity. The former must match the pre-dispatch mapping's provider identity; the latter must match the artifact manifest's recipient/client identity.

## Run locally

After supplying real, owner-approved identity-provider metadata and durable local paths:

    dotnet run --project src/ServerApp.Host/ServerApp.Host.csproj --configuration Release

The host binds only to the configured loopback address. A remote CiAi provider cannot reach this local listener; remote HTTPS ingress requires a separately reviewed deployment design and explicit owner approval.

## Next implementation gates

1. Add a production HTTPS ingress/host adapter without weakening the loopback default.
2. Independently observe provider run/job state and bind it to the persisted dispatch.
3. Retrieve artifacts only from the registered origin; verify size, digest, schema, and provenance.
4. Persist accepted evidence separately from notice receipt.
5. Add the human approval receipt and replay-safe Execution task transition.
