using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using ServerApp.FileStore;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;
using TheSingularityWorkshop.Profiles;

namespace ServerApp.ExecutionHost;

public static class ServerAppAuthenticationSchemes
{
    public const string Human = "ServerAppHumanOidc";
    public const string CiAiProducer = "ServerAppCiAiProducerOidc";
    public const string ExternalIssuerClaim = "serverapp:external-issuer";
    public const string ExternalSubjectClaim = "serverapp:external-subject";
}

public sealed record ServerAppOidcAuthority(string Authority, string Audience);

/// <summary>
/// Explicit, provider-neutral OIDC configuration. The host operator chooses the issuer and
/// audience for human and machine principals; no provider or default identity is invented.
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
    string ProfileIdentityBindingsDirectory,
    string HumanApprovalQueueJournalPath)
{
    public static ServerAppOidcSettings FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var human = ReadAuthority(configuration, "ServerApp:Authentication:Human");
        var producer = ReadAuthority(configuration, "ServerApp:Authentication:CiAiProducer");
        var humanReadScope = Required(configuration, "ServerApp:Authentication:Human:ReadScope");
        var humanDecideScope = Required(configuration, "ServerApp:Authentication:Human:DecideScope");
        var producerIssuer = Required(configuration, "ServerApp:Authentication:CiAiProducer:Issuer");
        var producerSubject = Required(configuration, "ServerApp:Authentication:CiAiProducer:Subject");
        var producerRepository = Required(configuration, "ServerApp:Authentication:CiAiProducer:Repository");
        var producerRepositoryClaim = configuration["ServerApp:Authentication:CiAiProducer:RepositoryClaim"] ?? "repository";
        var producerScope = Required(configuration, "ServerApp:Authentication:CiAiProducer:RequiredScope");
        var senderIdentity = Required(configuration, "ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity");
        var identityDirectory = Path.GetFullPath(Required(configuration, "ServerApp:Storage:ProfileIdentityBindingsDirectory"));
        var approvalJournalPath = Path.GetFullPath(Required(configuration, "ServerApp:Storage:HumanApprovalQueueJournalPath"));

        var profileValues = configuration.GetSection("ServerApp:Authentication:Human:AllowedApproverProfileIds")
            .Get<string[]>() ?? [];
        var profiles = new HashSet<ProfileId>();
        foreach (var value in profileValues)
        {
            if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
                throw new InvalidOperationException("Every configured approver ProfileId must be a non-empty GUID.");
            profiles.Add(new ProfileId(id));
        }
        if (profiles.Count == 0)
            throw new InvalidOperationException("At least one explicitly authorized approver ProfileId must be configured.");

        var repositoryValues = configuration.GetSection("ServerApp:Authentication:Human:AllowedRepositories")
            .Get<string[]>() ?? [];
        var repositories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var repository in repositoryValues)
        {
            if (!IsCanonicalRepository(repository))
                throw new InvalidOperationException("Every approval repository must use canonical owner/name identity.");
            repositories.Add(repository);
        }
        if (repositories.Count == 0)
            throw new InvalidOperationException("At least one explicitly authorized approval repository must be configured.");

        if (!Uri.TryCreate(producerIssuer, UriKind.Absolute, out var producerIssuerUri) ||
            !string.Equals(producerIssuerUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(producerIssuerUri.UserInfo) ||
            !string.IsNullOrEmpty(producerIssuerUri.Query) ||
            !string.IsNullOrEmpty(producerIssuerUri.Fragment))
            throw new InvalidOperationException("CiAi producer issuer must be an absolute HTTPS OIDC issuer.");

        ValidateScope(humanReadScope, "Human read scope");
        ValidateScope(humanDecideScope, "Human decision scope");
        ValidateScope(producerScope, "CiAi producer scope");
        ValidateIdentity(producerIssuer, "CiAi producer issuer", 2048);
        ValidateIdentity(producerSubject, "CiAi producer subject", 512);
        ValidateIdentity(producerRepositoryClaim, "CiAi producer repository claim", 128);
        ValidateIdentity(senderIdentity, "Registered CiAi sender identity", 128);
        if (!IsCanonicalRepository(producerRepository))
            throw new InvalidOperationException("CiAi producer repository must use canonical owner/name identity.");

        return new ServerAppOidcSettings(
            human, producer, humanReadScope, humanDecideScope,
            producerIssuer, producerSubject, producerRepository, producerRepositoryClaim,
            producerScope, senderIdentity, profiles, repositories, identityDirectory, approvalJournalPath);
    }

    private static ServerAppOidcAuthority ReadAuthority(IConfiguration configuration, string path)
    {
        var authority = Required(configuration, path + ":Authority");
        var audience = Required(configuration, path + ":Audience");
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException($"OIDC authority '{path}:Authority' must be an absolute HTTPS URL.");
        ValidateIdentity(audience, path + " audience", 512);
        return new ServerAppOidcAuthority(authority, audience);
    }

    private static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Required host authentication setting '{key}' is not configured.");
        return value;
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

    private static bool IsCanonicalRepository(string? value)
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
/// Registers two independently validated OIDC bearer schemes. The human issuer and CiAi
/// producer issuer/audience are explicit configuration; endpoint authorizers still enforce
/// stable ProfileId, repository, subject, and scope policy after token validation.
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
        services.AddSingleton(_ => new HumanApprovalQueueHost(settings.HumanApprovalQueueJournalPath));
        services.AddSingleton<ICiAiArtifactNoticeAuthenticator, ServerAppOidcCiAiArtifactNoticeAuthenticator>();
        services.AddSingleton<IHumanApprovalQueueAuthorizer, ServerAppOidcHumanApprovalQueueAuthorizer>();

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
                var subject = context.Principal?.FindFirst("sub")?.Value;
                if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject) ||
                    issuer.Length > 2048 || subject.Length > 512 ||
                    issuer.Any(char.IsControl) || subject.Any(char.IsControl))
                {
                    context.Fail("Validated OIDC principal omitted a bounded issuer or subject.");
                    return Task.CompletedTask;
                }

                if (context.Principal?.Identity is not ClaimsIdentity identity)
                {
                    context.Fail("Validated OIDC principal has no claims identity.");
                    return Task.CompletedTask;
                }

                identity.AddClaim(new Claim(ServerAppAuthenticationSchemes.ExternalIssuerClaim, issuer));
                identity.AddClaim(new Claim(ServerAppAuthenticationSchemes.ExternalSubjectClaim, subject));
                return Task.CompletedTask;
            }
        };
    }
}
