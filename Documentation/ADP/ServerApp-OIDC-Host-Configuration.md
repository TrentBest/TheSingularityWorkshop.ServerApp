# ServerApp ADP OIDC host configuration

This is a provider-neutral OIDC boundary. The repository does not select an identity provider. The operator must configure one issuer/audience for human approval principals and one issuer/audience for the CiAi producer principal.

## Service registration

The listening application supplies its own Kestrel/listener and deployment configuration. In its service registration:

```csharp
builder.Services.AddServerAppOidcAuthentication(builder.Configuration);
builder.Services.AddServerAppCiAiEvidenceHost();
```

The application pipeline must invoke authentication and authorization middleware before mapping ADP endpoints:

```csharp
app.UseAuthentication();
app.UseAuthorization();

var approvals = app.Services.GetRequiredService<HumanApprovalQueueHost>();
var authorizer = app.Services.GetRequiredService<IHumanApprovalQueueAuthorizer>();
app.MapServerAppAdpEndpoints(approvals, authorizer);
```

Before calling `AddServerAppCiAiEvidenceHost`, the host must register its hardened `ICiAiArtifactTransport`, `IExecutionCiAiProviderRunObserver`, `IGitHubActionsArtifactArchiveDownloader`, `IGitHubActionsWorkflowDefinitionReader`, `JsonlCiAiRequestTaskMappingJournal`, `JsonlCiAiArtifactNoticeReceiptLedger`, `JsonlCiAiWorkflowEvidencePacketStore`, and `CiWorkflowObserverProfile`. The factory then binds those dependencies to the registered producer identity and producer repository from OIDC settings.

The host's `providerRepository` is the registered CiAi producer repository (for example, the repository that runs the producer workflow), not the candidate target repository. Candidate repository/task identity is loaded independently from the durable dispatch mapping.

## Required configuration

Use the host's secret/configuration provider. Do not commit issuer credentials, access tokens, private keys, or production identity bindings.

| Key | Meaning |
|---|---|
| `ServerApp:Authentication:Human:Authority` | Exact HTTPS OIDC authority for human approval users |
| `ServerApp:Authentication:Human:Audience` | Audience accepted for human approval requests |
| `ServerApp:Authentication:Human:ReadScope` | One scope required to read the approval queue |
| `ServerApp:Authentication:Human:DecideScope` | One scope required to approve/reject |
| `ServerApp:Authentication:Human:AllowedApproverProfileIds` | Explicit stable Profiles ProfileId allowlist |
| `ServerApp:Authentication:Human:AllowedRepositories` | Exact owner/repository allowlist; queue reads require one repository filter |
| `ServerApp:Authentication:CiAiProducer:Authority` | Exact HTTPS OIDC authority for the producer workload |
| `ServerApp:Authentication:CiAiProducer:Audience` | Audience minted for the ServerApp artifact-notice endpoint |
| `ServerApp:Authentication:CiAiProducer:Issuer` | Exact issuer claim expected from the validated producer token |
| `ServerApp:Authentication:CiAiProducer:Subject` | Exact subject claim expected from the validated producer token |
| `ServerApp:Authentication:CiAiProducer:Repository` | Exact producer repository claim; this is not the candidate repository |
| `ServerApp:Authentication:CiAiProducer:RepositoryClaim` | Optional claim name; defaults to `repository` |
| `ServerApp:Authentication:CiAiProducer:RequiredScope` | One scope required to submit an artifact notice |
| `ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity` | Host-owned identity returned after issuer/subject/repository/scope validation |
| `ServerApp:Storage:ProfileIdentityBindingsDirectory` | Durable directory for the Profiles external-identity binding journal |
| `ServerApp:Storage:HumanApprovalQueueJournalPath` | Durable JSONL journal path for human approval requests |

Both OIDC schemes require HTTPS metadata, signed tokens, issuer/audience/signature/lifetime validation, an expiry claim, and a 30-second clock-skew allowance. The machine and human schemes are separate; a valid human token cannot submit CiAi notices and a producer token cannot approve work.

## Profile identity bindings

The validated human token's issuer and subject are resolved through `IProfileExternalIdentityBindingStore` to a stable `ProfileId`. Only ProfileIds in the explicit approver allowlist can read or decide. The configured repository allowlist is checked on every request, and a decision requires a still-pending, unexpired approval.

The file-backed store is append-only, cross-process serialized, hash chained, and fail-closed on malformed, reordered, duplicated, or modified records. The hash chain detects corruption/tampering; it is not a keyed signature. Protect the storage directory with host filesystem ACLs and backups. This change does not add self-service account linking: bindings must be created through a separately trusted administrative/linking process.

## Notice versus evidence acceptance

`POST /api/v1/integrations/ciai/artifact-ready` preserves the exact bounded JSON body. ServerApp authenticates the producer, loads the persisted request mapping, and durably receipts the notice before it retrieves/verifies the nested packet and independently observes GitHub. The response keeps `noticeReceiptAccepted` separate from `evidenceAccepted`; a durable notice receipt is not itself permission to advance the execution lifecycle.

The host must supply pinned HTTPS clients with automatic redirects and proxies disabled, DNS/IP rebinding protection, and explicit artifact-origin allowlists. The endpoint mapping does not start a listener or deploy a service.

## Explicitly unresolved

- Which human OIDC provider/issuer and audience the operator will configure.
- Which producer OIDC issuer/audience/subject pattern CiAi will use in its workflow.
- The trusted account-linking procedure that creates external identity to ProfileId bindings.
- The host's listener, public/private network exposure, TLS termination, deployment, and runtime secret-management choices.
- The configured artifact storage origin(s) and their DNS/IP-pinned HTTP clients.

No default issuer, public listener, deployment target, credential store, billing activation, or publishing action is selected by this contract.
