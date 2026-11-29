using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;
using TheSingularityWorkshop.Profiles;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Authenticates the CiAi machine principal through the dedicated OIDC bearer scheme and
/// returns only the host-registered sender identity. No sender identity is read from the body.
/// </summary>
public sealed class ServerAppOidcCiAiArtifactNoticeAuthenticator : ICiAiArtifactNoticeAuthenticator
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ServerAppOidcSettings _settings;

    public ServerAppOidcCiAiArtifactNoticeAuthenticator(
        IHttpContextAccessor httpContextAccessor,
        ServerAppOidcSettings settings)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken)
    {
        var context = _httpContextAccessor.HttpContext
            ?? throw new UnauthorizedAccessException("CiAi notice authentication requires an active HTTP request.");
        var authentication = await context.AuthenticateAsync(ServerAppAuthenticationSchemes.CiAiProducer)
            .ConfigureAwait(false);
        if (!authentication.Succeeded || authentication.Principal is null)
            throw new UnauthorizedAccessException("CiAi producer OIDC authentication failed.");

        var principal = authentication.Principal;
        var issuer = principal.FindFirst(ServerAppAuthenticationSchemes.ExternalIssuerClaim)?.Value;
        var subject = principal.FindFirst(ServerAppAuthenticationSchemes.ExternalSubjectClaim)?.Value;
        var repository = principal.FindFirst(_settings.ProducerRepositoryClaim)?.Value;
        if (!string.Equals(issuer, _settings.ProducerIssuer, StringComparison.Ordinal) ||
            !string.Equals(subject, _settings.ProducerSubject, StringComparison.Ordinal) ||
            !string.Equals(repository, _settings.ProducerRepository, StringComparison.OrdinalIgnoreCase) ||
            !HasScope(principal, _settings.ProducerRequiredScope))
            throw new UnauthorizedAccessException("CiAi producer identity, repository, or required scope is not registered.");

        return _settings.RegisteredProducerIdentity;
    }

    internal static bool HasScope(ClaimsPrincipal principal, string requiredScope)
    {
        var scopes = principal.FindAll("scope").Concat(principal.FindAll("scp"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return scopes.Contains(requiredScope, StringComparer.Ordinal);
    }
}

/// <summary>
/// Human approval authorizer that resolves only a validated OIDC issuer/subject pair to a
/// stable Profiles ProfileId. A ProfileId alone grants nothing: the configured approver and
/// repository allowlists plus endpoint-specific scopes are checked on every request.
/// </summary>
public sealed class ServerAppOidcHumanApprovalQueueAuthorizer : IHumanApprovalQueueAuthorizer
{
    private readonly IProfileExternalIdentityBindingStore _identityBindings;
    private readonly HumanApprovalQueueHost _approvals;
    private readonly ServerAppOidcSettings _settings;
    private readonly TimeProvider _timeProvider;

    public ServerAppOidcHumanApprovalQueueAuthorizer(
        IProfileExternalIdentityBindingStore identityBindings,
        HumanApprovalQueueHost approvals,
        ServerAppOidcSettings settings,
        TimeProvider? timeProvider = null)
    {
        _identityBindings = identityBindings ?? throw new ArgumentNullException(nameof(identityBindings));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<bool> CanReadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var repositoryValues = context.Request.Query["repository"];
        if (repositoryValues.Count != 1 || string.IsNullOrWhiteSpace(repositoryValues[0]) ||
            !_settings.AllowedRepositories.Contains(repositoryValues[0]!))
            return false;

        var authenticated = await ResolveProfileAsync(context, cancellationToken).ConfigureAwait(false);
        return authenticated is { } identity &&
            _settings.AllowedApproverProfiles.Contains(identity.ProfileId) &&
            ServerAppOidcCiAiArtifactNoticeAuthenticator.HasScope(
                identity.Principal, _settings.HumanReadScope);
    }

    public async ValueTask<bool> CanDecideAsync(
        HttpContext context,
        string approvalId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(approvalId) || approvalId.Length > 128)
            return false;

        var authenticated = await ResolveProfileAsync(context, cancellationToken).ConfigureAwait(false);
        if (authenticated is not { } identity ||
            !_settings.AllowedApproverProfiles.Contains(identity.ProfileId) ||
            !ServerAppOidcCiAiArtifactNoticeAuthenticator.HasScope(
                identity.Principal, _settings.HumanDecideScope))
            return false;

        HumanApprovalRequest approval;
        try
        {
            approval = _approvals.Store.Get(approvalId);
        }
        catch (KeyNotFoundException)
        {
            return false;
        }

        return approval.Status == HumanApprovalStatus.Pending &&
            approval.ExpiresAt > _timeProvider.GetUtcNow() &&
            _settings.AllowedRepositories.Contains(approval.Repository);
    }

    public async ValueTask<string?> GetActorAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var authenticated = await ResolveProfileAsync(context, cancellationToken).ConfigureAwait(false);
        if (authenticated is not { } identity ||
            !_settings.AllowedApproverProfiles.Contains(identity.ProfileId))
            return null;
        return identity.ProfileId.ToString();
    }

    private async ValueTask<AuthenticatedProfile?> ResolveProfileAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var authentication = await context.AuthenticateAsync(ServerAppAuthenticationSchemes.Human)
            .ConfigureAwait(false);
        if (!authentication.Succeeded || authentication.Principal?.Identity?.IsAuthenticated != true)
            return null;

        var issuer = authentication.Principal.FindFirst(
            ServerAppAuthenticationSchemes.ExternalIssuerClaim)?.Value;
        var subject = authentication.Principal.FindFirst(
            ServerAppAuthenticationSchemes.ExternalSubjectClaim)?.Value;
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
            return null;

        var binding = await _identityBindings.FindByExternalIdentityAsync(
            new TheSingularityWorkshop.Profiles.ExternalIdentityReference(issuer, subject),
            cancellationToken).ConfigureAwait(false);
        return binding is null
            ? null
            : new AuthenticatedProfile(authentication.Principal, binding.ProfileId);
    }

    private sealed record AuthenticatedProfile(ClaimsPrincipal Principal, ProfileId ProfileId);
}
