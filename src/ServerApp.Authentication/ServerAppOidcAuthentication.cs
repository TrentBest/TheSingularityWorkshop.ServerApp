using System.Collections.Frozen;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using ServerApp.FileStore;
using TheSingularityWorkshop.Profiles;

namespace ServerApp.Authentication;

public static class ServerAppAuthenticationSchemes
{
    public const string Human = "ServerAppHumanOidc";
    public const string CiAiProducer = "ServerAppCiAiProducerOidc";
    public const string ExternalIssuerClaim = "serverapp:external-issuer";
    public const string ExternalSubjectClaim = "serverapp:external-subject";
}

/// <summary>One explicit HTTPS issuer and audience pair for a distinct principal class.</summary>
public sealed record ServerAppOidcAuthority(string Authority, string Audience);

/// <summary>
/// Host-owned OIDC policy. Human and producer principals use separate issuers/audiences,
/// scopes, and authorization rules. No provider default or credential is invented.
/// </summary>
public sealed record ServerAppOidcSettings(
    ServerAppOidcAuthority Human,
    ServerAppOidcAuthority CiAiProducer,
    string HumanReadScope,
    string HumanDecideScope,
    string ProducerIssuer,
    string ProducerSubject,
    string ProducerRepository,
    string ProducerRepositoryClaim,
    string ProducerRequiredScope,
    string RegisteredProducerIdentity,
    IReadOnlySet<ProfileId> AllowedApproverProfiles,
    IReadOnlySet<string> AllowedRepositories,
    string ProfileIdentityBindingsDirectory)
{
    public static ServerAppOidcSettings FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var human = ReadAuthority(configuration, "ServerApp:Authentication:Human");
        var producer = ReadAuthority(configuration, "ServerApp:Authentication:CiAiProducer");
        var humanAuthorityKey = new Uri(human.Authority).GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.SafeUnescaped).TrimEnd('/');
        var producerAuthorityKey = new Uri(producer.Authority).GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.SafeUnescaped).TrimEnd('/');
        if (string.Equals(humanAuthorityKey, producerAuthorityKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(human.Audience, producer.Audience, StringComparison.Ordinal))
            throw new InvalidOperationException("Human and producer schemes must not share the same authority and audience pair.");
        var humanReadScope = Required(configuration, "ServerApp:Authentication:Human:ReadScope");
        var humanDecideScope = Required(configuration, "ServerApp:Authentication:Human:DecideScope");
        var producerIssuer = Required(configuration, "ServerApp:Authentication:CiAiProducer:Issuer");
        var producerSubject = Required(configuration, "ServerApp:Authentication:CiAiProducer:Subject");
        var producerRepository = Required(configuration, "ServerApp:Authentication:CiAiProducer:Repository");
        var producerRepositoryClaim = configuration["ServerApp:Authentication:CiAiProducer:RepositoryClaim"] ?? "repository";
        var producerScope = Required(configuration, "ServerApp:Authentication:CiAiProducer:RequiredScope");
        var senderIdentity = Required(configuration, "ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity");
        var identityDirectorySetting = Required(configuration, "ServerApp:Storage:ProfileIdentityBindingsDirectory");
        if (!Path.IsPathFullyQualified(identityDirectorySetting))
            throw new InvalidOperationException("Profile identity binding storage must use an absolute host-owned path.");
        var identityDirectory = Path.GetFullPath(identityDirectorySetting);

        var profiles = new HashSet<ProfileId>();
        foreach (var value in Children(configuration, "ServerApp:Authentication:Human:AllowedApproverProfileIds"))
        {
            if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
                throw new InvalidOperationException("Every configured approver ProfileId must be a non-empty GUID.");
            profiles.Add(new ProfileId(id));
        }
        if (profiles.Count == 0)
            throw new InvalidOperationException("At least one explicitly authorized approver ProfileId must be configured.");

        var repositories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var repository in Children(configuration, "ServerApp:Authentication:Human:AllowedRepositories"))
        {
            if (!IsCanonicalRepository(repository))
                throw new InvalidOperationException("Every approval repository must use canonical owner/name identity.");
            repositories.Add(repository);
        }
        if (repositories.Count == 0)
            throw new InvalidOperationException("At least one explicitly authorized approval repository must be configured.");

        ValidateHttpsIssuer(producerIssuer, "CiAi producer issuer");
        ValidateScope(humanReadScope, "Human read scope");
        ValidateScope(humanDecideScope, "Human decision scope");
        if (string.Equals(humanReadScope, humanDecideScope, StringComparison.Ordinal))
            throw new InvalidOperationException("Human read and decision scopes must be distinct.");
        ValidateScope(producerScope, "CiAi producer scope");
        ValidateIdentity(producerSubject, "CiAi producer subject", 512);
        ValidateIdentity(producerRepositoryClaim, "CiAi producer repository claim", 128);
        if (producerRepositoryClaim.Any(char.IsWhiteSpace) ||
            producerRepositoryClaim is "iss" or "sub" ||
            producerRepositoryClaim == ServerAppAuthenticationSchemes.ExternalIssuerClaim ||
            producerRepositoryClaim == ServerAppAuthenticationSchemes.ExternalSubjectClaim)
            throw new InvalidOperationException("CiAi producer repository claim must be a distinct, exact custom claim name.");
        ValidateIdentity(senderIdentity, "Registered CiAi sender identity", 128);
        if (senderIdentity.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Registered CiAi sender identity must be one exact identity token.");
        if (!IsCanonicalRepository(producerRepository))
            throw new InvalidOperationException("CiAi producer repository must use canonical owner/name identity.");

        return new ServerAppOidcSettings(
            human, producer, humanReadScope, humanDecideScope,
            producerIssuer, producerSubject, producerRepository, producerRepositoryClaim,
            producerScope, senderIdentity,
            profiles.ToFrozenSet(), repositories.ToFrozenSet(StringComparer.OrdinalIgnoreCase), identityDirectory);
    }

    private static ServerAppOidcAuthority ReadAuthority(IConfiguration configuration, string path)
    {
        var authority = Required(configuration, path + ":Authority");
        var audience = Required(configuration, path + ":Audience");
        ValidateHttpsIssuer(authority, path + " authority");
        ValidateIdentity(audience, path + " audience", 512);
        return new ServerAppOidcAuthority(authority, audience);
    }

    private static IEnumerable<string> Children(IConfiguration configuration, string path) =>
        configuration.GetSection(path).GetChildren()
            .Select(child => child.Value)
            .OfType<string>()
            .Where(value => !string.IsNullOrWhiteSpace(value));

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Required host authentication setting '{key}' is not configured.");
        return value;
    }

    private static void ValidateHttpsIssuer(string value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException($"{name} must be an absolute HTTPS URL without user-info, query, or fragment.");
    }

    private static void ValidateScope(string value, string name)
    {
        ValidateIdentity(value, name, 256);
        if (value.Any(char.IsWhiteSpace))
            throw new InvalidOperationException($"{name} must be one exact scope token.");
    }

    private static void ValidateIdentity(string value, string name, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum || value.Any(char.IsControl))
            throw new InvalidOperationException($"{name} is missing or outside its configured bounds.");
    }

    internal static bool IsCanonicalRepository(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 201)
            return false;
        var parts = value.Split('/');
        return parts.Length == 2 && parts.All(part =>
            part.Length is > 0 and <= 100 && part is not "." and not ".." &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }
}

/// <summary>
/// Registers independent human and CiAi producer JWT bearer schemes. Signature, issuer,
/// audience, lifetime, and HTTPS metadata validation are delegated to JwtBearer; host policy
/// then enforces exact issuer/subject/repository/scope and Profiles mapping.
/// </summary>
public static class ServerAppOidcAuthenticationExtensions
{
    public static IServiceCollection AddServerAppOidcAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        var settings = ServerAppOidcSettings.FromConfiguration(configuration);
        services.AddSingleton(settings);
        services.AddHttpContextAccessor();
        services.AddSingleton<IProfileExternalIdentityBindingStore>(
            _ => new FileProfileExternalIdentityBindingStore(settings.ProfileIdentityBindingsDirectory));
        services.AddSingleton<ServerAppOidcHumanProfileResolver>();
        services.AddSingleton<ICiAiArtifactNoticeAuthenticator, ServerAppOidcCiAiArtifactNoticeAuthenticator>();

        var authentication = services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = ServerAppAuthenticationSchemes.Human;
            options.DefaultChallengeScheme = ServerAppAuthenticationSchemes.Human;
        });
        authentication.AddJwtBearer(ServerAppAuthenticationSchemes.Human,
            options => ConfigureBearer(options, settings.Human));
        authentication.AddJwtBearer(ServerAppAuthenticationSchemes.CiAiProducer,
            options => ConfigureBearer(options, settings.CiAiProducer));
        services.AddAuthorization();
        return services;
    }

    private static void ConfigureBearer(JwtBearerOptions options, ServerAppOidcAuthority authority)
    {
        options.Authority = authority.Authority;
        options.Audience = authority.Audience;
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.SaveToken = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudience = authority.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub"
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var issuer = context.SecurityToken?.Issuer;
                var identities = context.Principal?.Identities.ToArray() ?? [];
                var subjectClaims = context.Principal?.FindAll("sub").ToArray() ?? [];
                var subject = identities.Length == 1 && subjectClaims.Length == 1 ? subjectClaims[0].Value : null;
                if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject) ||
                    issuer.Length > 2048 || subject.Length > 512 ||
                    issuer.Any(char.IsControl) || subject.Any(char.IsControl))
                {
                    context.Fail("Validated OIDC principal omitted a bounded issuer or subject.");
                    return Task.CompletedTask;
                }

                if (identities.Length != 1)
                {
                    context.Fail("Validated OIDC principal must contain exactly one claims identity.");
                    return Task.CompletedTask;
                }

                ServerAppOidcValidatedClaims.Replace(identities[0], issuer, subject);
                return Task.CompletedTask;
            }
        };
    }
}

/// <summary>Host-supplied authentication seam for exact CiAi artifact-notice request bytes.</summary>
public interface ICiAiArtifactNoticeAuthenticator
{
    ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Resolves an already-authenticated human OIDC principal to a stable ProfileId.
/// A mapping lookup is not authentication; this class deliberately accepts a principal
/// only after the JWT bearer scheme has validated it.
/// </summary>
public sealed class ServerAppOidcHumanIdentity
{
    internal ServerAppOidcHumanIdentity(ProfileId profileId, bool hasReadScope, bool hasDecideScope)
    {
        if (profileId == default) throw new ArgumentException("A resolved ProfileId must be initialized.", nameof(profileId));
        ProfileId = profileId;
        HasReadScope = hasReadScope;
        HasDecideScope = hasDecideScope;
    }

    public ProfileId ProfileId { get; }
    internal bool HasReadScope { get; }
    internal bool HasDecideScope { get; }
}

/// <summary>
/// Resolves a human only by authenticating the dedicated human bearer scheme and then
/// looking up its validated issuer/subject pair. Callers cannot supply an arbitrary ProfileId.
/// </summary>
public sealed class ServerAppOidcHumanProfileResolver
{
    private readonly IProfileExternalIdentityBindingStore _identityBindings;
    private readonly ServerAppOidcSettings _settings;

    public ServerAppOidcHumanProfileResolver(
        IProfileExternalIdentityBindingStore identityBindings,
        ServerAppOidcSettings settings)
    {
        _identityBindings = identityBindings ?? throw new ArgumentNullException(nameof(identityBindings));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async ValueTask<ServerAppOidcHumanIdentity?> ResolveAsync(
        HttpContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var authentication = await context.AuthenticateAsync(ServerAppAuthenticationSchemes.Human)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!authentication.Succeeded || authentication.Principal?.Identity?.IsAuthenticated != true ||
            !string.Equals(authentication.Ticket?.AuthenticationScheme, ServerAppAuthenticationSchemes.Human, StringComparison.Ordinal))
            return null;

        var issuer = authentication.Principal.FindFirst(ServerAppAuthenticationSchemes.ExternalIssuerClaim)?.Value;
        var subject = authentication.Principal.FindFirst(ServerAppAuthenticationSchemes.ExternalSubjectClaim)?.Value;
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
            return null;

        var binding = await _identityBindings.FindByExternalIdentityAsync(
            new ExternalIdentityReference(issuer, subject), cancellationToken).ConfigureAwait(false);
        return binding is null ? null : new ServerAppOidcHumanIdentity(
            binding.ProfileId,
            ServerAppOidcCiAiArtifactNoticeAuthenticator.HasScope(authentication.Principal, _settings.HumanReadScope),
            ServerAppOidcCiAiArtifactNoticeAuthenticator.HasScope(authentication.Principal, _settings.HumanDecideScope));
    }
}

/// <summary>
/// Authenticates the CiAi producer through its dedicated bearer scheme and returns only the
/// host-registered sender identity. Sender identity is never accepted from the request body.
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
        cancellationToken.ThrowIfCancellationRequested();
        var context = _httpContextAccessor.HttpContext
            ?? throw new UnauthorizedAccessException("CiAi notice authentication requires an active HTTP request.");
        var authentication = await context.AuthenticateAsync(ServerAppAuthenticationSchemes.CiAiProducer)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!authentication.Succeeded || authentication.Principal is null ||
            !string.Equals(authentication.Ticket?.AuthenticationScheme, ServerAppAuthenticationSchemes.CiAiProducer, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("CiAi producer OIDC authentication failed.");
        return ResolveSenderIdentity(authentication.Principal, _settings);
    }

    internal static string ResolveSenderIdentity(ClaimsPrincipal principal, ServerAppOidcSettings settings)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(settings);
        if (principal.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("CiAi producer principal is not authenticated.");

        var issuer = principal.FindFirst(ServerAppAuthenticationSchemes.ExternalIssuerClaim)?.Value;
        var subject = principal.FindFirst(ServerAppAuthenticationSchemes.ExternalSubjectClaim)?.Value;
        var repositoryClaims = principal.FindAll(settings.ProducerRepositoryClaim).ToArray();
        var repository = repositoryClaims.Length == 1 ? repositoryClaims[0].Value : null;
        if (!string.Equals(issuer, settings.ProducerIssuer, StringComparison.Ordinal) ||
            !string.Equals(subject, settings.ProducerSubject, StringComparison.Ordinal) ||
            !string.Equals(repository, settings.ProducerRepository, StringComparison.OrdinalIgnoreCase) ||
            !HasScope(principal, settings.ProducerRequiredScope))
            throw new UnauthorizedAccessException("CiAi producer issuer, subject, repository, or required scope is not registered.");

        return settings.RegisteredProducerIdentity;
    }

    internal static bool HasScope(ClaimsPrincipal principal, string requiredScope)
    {
        var scopes = principal.FindAll("scope").Concat(principal.FindAll("scp"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return scopes.Contains(requiredScope, StringComparer.Ordinal);
    }
}

/// <summary>Human approval scope and repository allowlist evaluation after ProfileId resolution.</summary>
public static class ServerAppOidcHumanAuthorizationPolicy
{
    public static bool CanRead(
        ServerAppOidcHumanIdentity identity,
        string repository,
        ServerAppOidcSettings settings) =>
        IsAllowed(identity, repository, settings) && identity.HasReadScope;

    public static bool CanDecide(
        ServerAppOidcHumanIdentity identity,
        string repository,
        ServerAppOidcSettings settings) =>
        IsAllowed(identity, repository, settings) && identity.HasDecideScope;

    private static bool IsAllowed(
        ServerAppOidcHumanIdentity identity,
        string repository,
        ServerAppOidcSettings settings) =>
        identity is not null &&
        identity.ProfileId != default &&
        settings.AllowedApproverProfiles.Contains(identity.ProfileId) &&
        ServerAppOidcSettings.IsCanonicalRepository(repository) &&
        settings.AllowedRepositories.Contains(repository);
}


internal static class ServerAppOidcValidatedClaims
{
    internal static void Replace(ClaimsIdentity identity, string issuer, string subject)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (string.IsNullOrWhiteSpace(issuer) || issuer.Length > 2048 || issuer.Any(char.IsControl))
            throw new ArgumentException("Validated issuer is missing or outside its bounds.", nameof(issuer));
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 512 || subject.Any(char.IsControl))
            throw new ArgumentException("Validated subject is missing or outside its bounds.", nameof(subject));

        foreach (var claim in identity.FindAll(ServerAppAuthenticationSchemes.ExternalIssuerClaim).ToArray())
            identity.RemoveClaim(claim);
        foreach (var claim in identity.FindAll(ServerAppAuthenticationSchemes.ExternalSubjectClaim).ToArray())
            identity.RemoveClaim(claim);
        identity.AddClaim(new Claim(ServerAppAuthenticationSchemes.ExternalIssuerClaim, issuer));
        identity.AddClaim(new Claim(ServerAppAuthenticationSchemes.ExternalSubjectClaim, subject));
    }
}
