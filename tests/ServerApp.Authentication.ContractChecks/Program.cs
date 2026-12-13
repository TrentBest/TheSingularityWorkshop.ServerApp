using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ServerApp.Authentication;
using ServerApp.FileStore;
using TheSingularityWorkshop.Profiles;

var tests = new (string Name, Func<Task> Run)[]
{
    ("OIDC settings require explicit HTTPS authorities, audiences, scopes, and allowlists", SettingsRequireExplicitTrustedConfiguration),
    ("human and producer JWT bearer schemes enforce strict independent validation", RegistersStrictSeparateBearerSchemes),
    ("producer identity requires exact issuer, subject, repository, and scope", ProducerIdentityRequiresExactClaims),
    ("human principal resolves through provider-qualified Profiles binding", HumanIdentityResolvesToProfile),
    ("human read and decision policy requires approved ProfileId, repository, and separate scopes", HumanPolicyRequiresAllGates)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{test.Name}: {exception}");
        Console.WriteLine($"FAIL {test.Name}: {exception.Message}");
    }
}
if (failures.Count > 0)
{
    Console.Error.WriteLine($"{failures.Count} authentication contract check(s) failed.");
    Environment.ExitCode = 1;
}
else
{
    Console.WriteLine($"All {tests.Length} authentication contract checks passed.");
}

static Task SettingsRequireExplicitTrustedConfiguration()
{
    var settings = ServerAppOidcSettings.FromConfiguration(Configuration());
    Assert(settings.Human.Authority == "https://human.example/", "Human authority was not retained.");
    Assert(settings.CiAiProducer.Audience == "serverapp-producer", "Producer audience was not retained.");
    Assert(settings.AllowedApproverProfiles.Count == 1, "Approver allowlist was not parsed.");
    Assert(settings.AllowedRepositories.Contains("TrentBest/ServerApp"), "Repository allowlist was not parsed.");

    var missing = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
    AssertThrows<InvalidOperationException>(() => ServerAppOidcSettings.FromConfiguration(missing));

    var insecure = Configuration(new Dictionary<string, string?>
    {
        ["ServerApp:Authentication:Human:Authority"] = "http://human.example/"
    });
    AssertThrows<InvalidOperationException>(() => ServerAppOidcSettings.FromConfiguration(insecure));
    var sharedScope = Configuration(new Dictionary<string, string?>
    {
        ["ServerApp:Authentication:Human:DecideScope"] = "serverapp:approvals:read"
    });
    AssertThrows<InvalidOperationException>(() => ServerAppOidcSettings.FromConfiguration(sharedScope));
    return Task.CompletedTask;
}

static Task RegistersStrictSeparateBearerSchemes()
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddServerAppOidcAuthentication(Configuration());
    using var provider = services.BuildServiceProvider();
    var monitor = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
    var human = monitor.Get(ServerAppAuthenticationSchemes.Human);
    var producer = monitor.Get(ServerAppAuthenticationSchemes.CiAiProducer);

    Assert(human.Authority == "https://human.example/" && human.Audience == "serverapp-human",
        "Human scheme did not receive its dedicated issuer and audience.");
    Assert(producer.Authority == "https://producer.example/" && producer.Audience == "serverapp-producer",
        "Producer scheme did not receive its dedicated issuer and audience.");
    foreach (var options in new[] { human, producer })
    {
        var validation = options.TokenValidationParameters;
        Assert(options.RequireHttpsMetadata && !options.SaveToken && !options.IncludeErrorDetails,
            "Bearer transport or token-retention policy is not strict.");
        Assert(validation.ValidateIssuer && validation.ValidateAudience && validation.ValidateLifetime &&
               validation.ValidateIssuerSigningKey && validation.RequireSignedTokens &&
               validation.RequireExpirationTime && validation.ClockSkew == TimeSpan.FromSeconds(30),
            "JWT signature, issuer, audience, expiry, or clock-skew validation is not strict.");
    }
    return Task.CompletedTask;
}

static Task ProducerIdentityRequiresExactClaims()
{
    var settings = ServerAppOidcSettings.FromConfiguration(Configuration());
    var valid = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, settings.ProducerIssuer,
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, settings.ProducerSubject,
        settings.ProducerRepositoryClaim, settings.ProducerRepository,
        "scope", settings.ProducerRequiredScope);
    Assert(ServerAppOidcCiAiArtifactNoticeAuthenticator.ResolveSenderIdentity(valid, settings) ==
           settings.RegisteredProducerIdentity, "Valid registered producer was not resolved.");

    var wrongRepository = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, settings.ProducerIssuer,
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, settings.ProducerSubject,
        settings.ProducerRepositoryClaim, "attacker/repository",
        "scope", settings.ProducerRequiredScope);
    AssertThrows<UnauthorizedAccessException>(() =>
        ServerAppOidcCiAiArtifactNoticeAuthenticator.ResolveSenderIdentity(wrongRepository, settings));

    var wrongIssuer = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://attacker.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, settings.ProducerSubject,
        settings.ProducerRepositoryClaim, settings.ProducerRepository,
        "scope", settings.ProducerRequiredScope);
    AssertThrows<UnauthorizedAccessException>(() =>
        ServerAppOidcCiAiArtifactNoticeAuthenticator.ResolveSenderIdentity(wrongIssuer, settings));

    var missingScope = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, settings.ProducerIssuer,
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, settings.ProducerSubject,
        settings.ProducerRepositoryClaim, settings.ProducerRepository,
        "scope", "read:only");
    AssertThrows<UnauthorizedAccessException>(() =>
        ServerAppOidcCiAiArtifactNoticeAuthenticator.ResolveSenderIdentity(missingScope, settings));
    return Task.CompletedTask;
}

static async Task HumanIdentityResolvesToProfile()
{
    using var directory = new TemporaryDirectory();
    var store = new FileProfileExternalIdentityBindingStore(directory.Path);
    var resolver = new ServerAppOidcHumanProfileResolver(store);
    var firstProfile = ProfileId.New();
    var secondProfile = ProfileId.New();
    var sharedSubject = "same-provider-subject";
    await store.TryAddAsync(new ProfileExternalIdentityBinding(
        firstProfile, new ExternalIdentityReference("https://issuer-a.example/", sharedSubject)));
    await store.TryAddAsync(new ProfileExternalIdentityBinding(
        secondProfile, new ExternalIdentityReference("https://issuer-b.example/", sharedSubject)));

    var first = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://issuer-a.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, sharedSubject);
    var second = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://issuer-b.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, sharedSubject);
    var unknown = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://unknown.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, sharedSubject);
    var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

    Assert(await resolver.ResolveAsync(first) == firstProfile, "Issuer A did not resolve to its bound ProfileId.");
    Assert(await resolver.ResolveAsync(second) == secondProfile, "Issuer B did not resolve to its distinct ProfileId.");
    Assert(await resolver.ResolveAsync(unknown) is null, "Unknown external identity unexpectedly resolved.");
    Assert(await resolver.ResolveAsync(anonymous) is null, "Anonymous principal unexpectedly resolved.");
}

static Task HumanPolicyRequiresAllGates()
{
    var settings = ServerAppOidcSettings.FromConfiguration(Configuration());
    var allowedProfile = settings.AllowedApproverProfiles.Single();
    var principal = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://human.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, "human-subject",
        "scope", $"{settings.HumanReadScope} {settings.HumanDecideScope}");
    Assert(ServerAppOidcHumanAuthorizationPolicy.CanRead(allowedProfile, principal, "TrentBest/ServerApp", settings),
        "Authorized read principal was rejected.");
    Assert(ServerAppOidcHumanAuthorizationPolicy.CanDecide(allowedProfile, principal, "TrentBest/ServerApp", settings),
        "Authorized decision principal was rejected.");
    Assert(!ServerAppOidcHumanAuthorizationPolicy.CanRead(allowedProfile, principal, "other/repository", settings),
        "Repository outside the allowlist was accepted.");
    Assert(!ServerAppOidcHumanAuthorizationPolicy.CanDecide(ProfileId.New(), principal, "TrentBest/ServerApp", settings),
        "Profile outside the approver allowlist was accepted.");

    var readOnly = Principal(
        ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://human.example/",
        ServerAppAuthenticationSchemes.ExternalSubjectClaim, "human-subject",
        "scope", settings.HumanReadScope);
    Assert(ServerAppOidcHumanAuthorizationPolicy.CanRead(allowedProfile, readOnly, "TrentBest/ServerApp", settings),
        "Read scope was not honored.");
    Assert(!ServerAppOidcHumanAuthorizationPolicy.CanDecide(allowedProfile, readOnly, "TrentBest/ServerApp", settings),
        "Read-only principal was allowed to decide.");
    return Task.CompletedTask;
}

static IConfiguration Configuration(Dictionary<string, string?>? overrides = null)
{
    var values = new Dictionary<string, string?>
    {
        ["ServerApp:Authentication:Human:Authority"] = "https://human.example/",
        ["ServerApp:Authentication:Human:Audience"] = "serverapp-human",
        ["ServerApp:Authentication:Human:ReadScope"] = "serverapp:approvals:read",
        ["ServerApp:Authentication:Human:DecideScope"] = "serverapp:approvals:decide",
        ["ServerApp:Authentication:Human:AllowedApproverProfileIds:0"] = "11111111-1111-1111-1111-111111111111",
        ["ServerApp:Authentication:Human:AllowedRepositories:0"] = "TrentBest/ServerApp",
        ["ServerApp:Authentication:CiAiProducer:Authority"] = "https://producer.example/",
        ["ServerApp:Authentication:CiAiProducer:Audience"] = "serverapp-producer",
        ["ServerApp:Authentication:CiAiProducer:Issuer"] = "https://producer.example/",
        ["ServerApp:Authentication:CiAiProducer:Subject"] = "ciai-service-principal",
        ["ServerApp:Authentication:CiAiProducer:Repository"] = "TrentBest/CiAi",
        ["ServerApp:Authentication:CiAiProducer:RepositoryClaim"] = "repository",
        ["ServerApp:Authentication:CiAiProducer:RequiredScope"] = "serverapp:artifact:publish",
        ["ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity"] = "ciai-production",
        ["ServerApp:Storage:ProfileIdentityBindingsDirectory"] = Path.Combine(Path.GetTempPath(), "serverapp-auth-settings")
    };
    if (overrides is not null)
        foreach (var pair in overrides) values[pair.Key] = pair.Value;
    return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}

static ClaimsPrincipal Principal(params string[] pairs)
{
    if (pairs.Length % 2 != 0) throw new ArgumentException("Claims must be key/value pairs.");
    var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "contract-test") };
    for (var i = 0; i < pairs.Length; i += 2)
        claims.Add(new Claim(pairs[i], pairs[i + 1]));
    return new ClaimsPrincipal(new ClaimsIdentity(claims, "contract-test"));
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertThrows<TException>(Action action) where TException : Exception
{
    try { action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}

sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory() => Path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "serverapp-auth-" + Guid.NewGuid().ToString("N"));
    public string Path { get; }
    public void Dispose()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
    }
}
