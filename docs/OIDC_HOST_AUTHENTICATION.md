# ServerApp OIDC Host Authentication

## Purpose and boundary

`ServerApp.Authentication` is the host-owned authentication and principal-policy layer. It composes two separate JWT bearer schemes:

- `ServerAppHumanOidc`: interactive human principals, resolved to a stable Profiles `ProfileId`.
- `ServerAppCiAiProducerOidc`: the registered CiAi producer principal, resolved to a host-configured sender identity.

The schemes are deliberately separate. A valid human token is not a producer token; a producer token is not a human approval identity. The package does not create accounts, auto-link email addresses, invent an issuer/audience, or store bearer tokens.

## Validation performed by JwtBearer

The host supplies distinct HTTPS authority and audience values for both schemes. JwtBearer is configured with:

- HTTPS metadata required;
- issuer and audience validation enabled;
- signature-key validation enabled;
- token lifetime and required expiration validation enabled;
- signed tokens required;
- 30-second clock skew;
- inbound claim mapping disabled;
- token saving and detailed authentication errors disabled.

After JwtBearer has validated the token, the event handler requires exactly one claims identity and exactly one `sub` claim, removes any token-supplied values for the reserved host issuer/subject claim names, and replaces them with the validated token issuer and `sub`. Unauthenticated principals or principals missing bounded issuer/subject values fail closed.

## Human identity resolution and authorization

`ServerAppOidcHumanProfileResolver` authenticates the dedicated human bearer scheme itself; callers cannot pass an arbitrary principal or ProfileId. It resolves the exact issuer/subject pair through Profiles' `IProfileExternalIdentityBindingStore`, backed by `FileProfileExternalIdentityBindingStore`, and returns an immutable `ServerAppOidcHumanIdentity` carrying the resolved ProfileId and the separately evaluated read/decision scope flags.

Resolution is a mapping operation, not authorization. `ServerAppOidcHumanAuthorizationPolicy` separately requires:

1. an authenticated principal;
2. a ProfileId in the explicit approver allowlist;
3. a canonical repository in the explicit repository allowlist; and
4. the requested scope.

Read and decision scopes must be distinct. A read-only principal cannot decide. A ProfileId without the configured repository and scope gates grants no authority.

## CiAi producer authentication

The human and producer schemes must not share the same authority-and-audience pair. The producer scheme requires the configured exact issuer, subject, exactly one repository claim under a distinct custom claim name, and one exact required scope. The authenticator explicitly authenticates the producer scheme and checks the returned ticket's scheme before returning only the host-registered sender identity. It never trusts a sender identity supplied in the notice body.

The producer's repository and subject are explicit configuration. There is no default GitHub App, service principal, tenant, issuer, audience, or scope.

## Required host configuration

The host must configure both authority/audience pairs, distinct human read/decision scopes, an explicit non-empty approver ProfileId allowlist, an explicit repository allowlist, the producer issuer/subject/repository/claim/scope, a registered sender identity, and the Profile identity journal directory.

No actual identity-provider tenant, audience, client secret, signing key, service principal, approver ProfileId, or production credential is supplied by this library. Host operators must establish and protect those values out of band.

## Current implementation limits

- The library registers authentication schemes and exposes profile-resolution, producer-authentication, and human policy services. It does not map HTTP endpoints or start a listener.
- No live identity provider has been configured, and no end-to-end signed-token exchange has been run against a real issuer. Contract checks validate configuration, strict independent JwtBearer options, reserved-claim replacement, exact producer issuer/subject/repository/scope claims, duplicate-claim rejection, cross-scheme isolation, issuer-qualified ProfileId resolution, and distinct human authorization gates.
- The producer authenticator is a seam for the future notice receiver. It does not itself accept, persist, retrieve, or verify a CiAi artifact.
- No human approval queue, evidence acceptance transition, or autonomous task dispatch is implemented by this project.
- The Profile identity journal is plaintext and uses an unkeyed SHA-256 chain. It is not an audit-grade keyed integrity service; filesystem ACLs and backups remain host responsibilities.

## Contract evidence

The authentication integration is included in `ServerApp.sln` and built by ServerApp CI. Its contract checks cover explicit configuration, independent strict bearer schemes, exact producer issuer/subject/repository/scope validation, issuer-qualified ProfileId resolution, and read-versus-decision scope separation.
