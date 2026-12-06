using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ServerApp.ExecutionHost;
using ServerApp.FileStore;
using TheSingularityWorkshop.Profiles;

internal static class ServerAppOidcAuthenticationContractChecks
{
    public static async Task RunAsync()
    {
        ConfigurationRequiresExplicitIssuersAndAllowLists();
        AuthenticationRegistrationCreatesIndependentBearerSchemes();
        await CiAiAuthenticatorAcceptsOnlyRegisteredProducerIdentity();
        await HumanApprovalAuthorizerResolvesProfileAndEnforcesRepositoryScope();
        Console.WriteLine("PASS OIDC settings, dual-scheme validation, producer identity, Profile binding, and approval authorization.");
    }

    private static void ConfigurationRequiresExplicitIssuersAndAllowLists()
    {
        var missing = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerApp:Authentication:Human:Authority"] = "https://human.example",
            ["ServerApp:Authentication:Human:Audience"] = "serverapp",
            ["ServerApp:Authentication:CiAiProducer:Authority"] = "https://machine.example",
            ["ServerApp:Authentication:CiAiProducer:Audience"] = "serverapp-ci",
            ["ServerApp:Authentication:Human:ReadScope"] = "approvals:read",
            ["ServerApp:Authentication:Human:DecideScope"] = "approvals:decide",
            ["ServerApp:Authentication:CiAiProducer:Issuer"] = "https://machine.example",
            ["ServerApp:Authentication:CiAiProducer:Subject"] = "repo:owner/ci",
            ["ServerApp:Authentication:CiAiProducer:Repository"] = "owner/ci",
            ["ServerApp:Authentication:CiAiProducer:RequiredScope"] = "artifacts:write",
            ["ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity"] = "ciai-production",
            ["ServerApp:Storage:ProfileIdentityBindingsDirectory"] = Path.GetTempPath(),
            ["ServerApp:Storage:HumanApprovalQueueJournalPath"] = Path.Combine(Path.GetTempPath(), "serverapp-approvals.jsonl")
        }).Build();

        AssertThrows<InvalidOperationException>(
            () => ServerAppOidcSettings.FromConfiguration(missing),
            "OIDC settings accepted an empty approver/repository allowlist.");

        var valid = ServerAppOidcSettings.FromConfiguration(CreateConfiguration(ProfileId.New()));
        Assert(valid.AllowedApproverProfiles.Count == 1, "Configured ProfileId allowlist was not parsed.");
        Assert(valid.AllowedRepositories.Contains("owner/repo"), "Configured repository allowlist was not parsed.");
        Assert(valid.Human.Authority == "https://human.example", "Human issuer authority changed during configuration.");
        Assert(valid.CiAiProducer.Audience == "serverapp-ci", "CiAi producer audience was not retained.");
    }

    private static void AuthenticationRegistrationCreatesIndependentBearerSchemes()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddServerAppAdpHost(CreateConfiguration(ProfileId.New()));
        using var provider = services.BuildServiceProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        var options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();

        Assert(schemes.GetSchemeAsync(ServerAppAuthenticationSchemes.Human).GetAwaiter().GetResult() is not null,
            "Human OIDC bearer scheme was not registered.");
        Assert(schemes.GetSchemeAsync(ServerAppAuthenticationSchemes.CiAiProducer).GetAwaiter().GetResult() is not null,
            "CiAi producer OIDC bearer scheme was not registered.");
        Assert(options.Get(ServerAppAuthenticationSchemes.Human).Authority == "https://human.example",
            "Human OIDC authority was not bound to the human scheme.");
        Assert(options.Get(ServerAppAuthenticationSchemes.CiAiProducer).Audience == "serverapp-ci",
            "CiAi audience was not bound to the producer scheme.");
        foreach (var scheme in new[] { ServerAppAuthenticationSchemes.Human, ServerAppAuthenticationSchemes.CiAiProducer })
        {
            var validation = options.Get(scheme).TokenValidationParameters;
            Assert(validation.ValidateIssuer && validation.ValidateAudience &&
                validation.ValidateLifetime && validation.ValidateIssuerSigningKey &&
                validation.RequireExpirationTime && validation.RequireSignedTokens &&
                validation.ClockSkew == TimeSpan.FromSeconds(30),
                $"OIDC scheme '{scheme}' does not fail closed on issuer, audience, signature, expiry, and clock skew.");
        }
        Assert(provider.GetRequiredService<IProfileExternalIdentityBindingStore>() is FileProfileExternalIdentityBindingStore,
            "OIDC registration did not register the durable Profiles binding store.");
        Assert(provider.GetRequiredService<HumanApprovalQueueHost>() is not null,
            "ADP host registration did not create the durable human approval queue.");
        Assert(provider.GetRequiredService<IHttpContextAccessor>() is not null,
            "ADP host registration did not provide request-scoped HttpContext access.");
        Assert(provider.GetRequiredService<ICiAiArtifactNoticeAuthenticator>() is ServerAppOidcCiAiArtifactNoticeAuthenticator,
            "ADP host registration did not bind artifact-notice authentication to the OIDC producer validator.");
        Assert(provider.GetRequiredService<IHumanApprovalQueueAuthorizer>() is ServerAppOidcHumanApprovalQueueAuthorizer,
            "ADP host registration did not bind approval authorization to the OIDC/Profile authorizer.");
        Assert(services.Any(descriptor => descriptor.ServiceType == typeof(ServerAppCiAiEvidenceHost)),
            "ADP host registration did not register the evidence consumer composition root.");
    }

    private static async Task CiAiAuthenticatorAcceptsOnlyRegisteredProducerIdentity()
    {
        var profileId = ProfileId.New();
        var settings = ServerAppOidcSettings.FromConfiguration(CreateConfiguration(profileId));
        var principal = Principal(
            settings.ProducerIssuer,
            settings.ProducerSubject,
            settings.ProducerRepository,
            settings.ProducerRequiredScope);
        var context = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.CiAiProducer] = principal
        });
        var accessor = new HttpContextAccessor { HttpContext = context };
        var authenticator = new ServerAppOidcCiAiArtifactNoticeAuthenticator(accessor, settings);

        var identity = await authenticator.AuthenticateSenderAsync(CancellationToken.None);
        Assert(identity == "ciai-production", "CiAi authenticator did not return the registered host identity.");

        var wrongRepository = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.CiAiProducer] = Principal(
                settings.ProducerIssuer, settings.ProducerSubject, "owner/other", settings.ProducerRequiredScope)
        });
        accessor.HttpContext = wrongRepository;
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => authenticator.AuthenticateSenderAsync(CancellationToken.None).AsTask(),
            "CiAi producer with a different repository was accepted.");

        var wrongIssuer = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.CiAiProducer] = Principal(
                "https://attacker.example", settings.ProducerSubject, settings.ProducerRepository,
                settings.ProducerRequiredScope)
        });
        accessor.HttpContext = wrongIssuer;
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => authenticator.AuthenticateSenderAsync(CancellationToken.None).AsTask(),
            "CiAi producer from an unregistered issuer was accepted.");

        var wrongSubject = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.CiAiProducer] = Principal(
                settings.ProducerIssuer, "unregistered-subject", settings.ProducerRepository,
                settings.ProducerRequiredScope)
        });
        accessor.HttpContext = wrongSubject;
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => authenticator.AuthenticateSenderAsync(CancellationToken.None).AsTask(),
            "CiAi producer with an unregistered subject was accepted.");

        var wrongScope = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.CiAiProducer] = Principal(
                settings.ProducerIssuer, settings.ProducerSubject, settings.ProducerRepository, "read:only")
        });
        accessor.HttpContext = wrongScope;
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => authenticator.AuthenticateSenderAsync(CancellationToken.None).AsTask(),
            "CiAi producer without the required notice scope was accepted.");
    }

    private static async Task HumanApprovalAuthorizerResolvesProfileAndEnforcesRepositoryScope()
    {
        using var directory = new TemporaryDirectory();
        var profileId = ProfileId.New();
        var settings = ServerAppOidcSettings.FromConfiguration(
            CreateConfiguration(profileId, directory.Path));
        var bindings = new FileProfileExternalIdentityBindingStore(Path.Combine(directory.Path, "bindings"));
        var external = new ExternalIdentityReference("https://human.example", "human-subject-17");
        Assert(await bindings.TryAddAsync(new ProfileExternalIdentityBinding(profileId, external)),
            "Test external identity binding could not be inserted.");

        var approvals = new HumanApprovalQueueHost(Path.Combine(directory.Path, "approvals.jsonl"));
        var now = DateTimeOffset.UtcNow;
        var approval = HumanApprovalRequest.Create(
            "approval-17", "task-17", "correlation-17", "turn-17", "owner/repo",
            new string('a', 40), "headless-ai", "introduce-candidate",
            "Introduce candidate SHA", "A human must approve source introduction.",
            "{\"candidateSha\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}",
            now.AddMinutes(-1), now.AddMinutes(30));
        approvals.Store.Create(approval);

        var principal = Principal(
            external.Issuer, external.Subject, repository: null, "approvals:read approvals:decide");
        var context = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.Human] = principal
        });
        context.Request.QueryString = new QueryString("?repository=owner%2Frepo");
        var authorizer = new ServerAppOidcHumanApprovalQueueAuthorizer(bindings, approvals, settings);

        Assert(await authorizer.CanReadAsync(context, CancellationToken.None),
            "Bound, allowlisted human could not read the authorized repository queue.");
        Assert(await authorizer.CanDecideAsync(context, "approval-17", CancellationToken.None),
            "Bound, allowlisted human could not decide a pending approval in the authorized repository.");
        Assert(await authorizer.GetActorAsync(context, CancellationToken.None) == profileId.ToString(),
            "Approval actor was not the stable Profiles ProfileId.");

        context.Request.QueryString = QueryString.Empty;
        Assert(!await authorizer.CanReadAsync(context, CancellationToken.None),
            "Queue read without an exact repository filter was allowed.");

        var otherProfile = ProfileId.New();
        var unapprovedPrincipal = Principal(
            "https://human.example", "unapproved-subject", repository: null, "approvals:read approvals:decide");
        Assert(await bindings.TryAddAsync(new ProfileExternalIdentityBinding(
            otherProfile, new ExternalIdentityReference("https://human.example", "unapproved-subject"))),
            "Unapproved test identity binding could not be inserted.");
        var unapprovedContext = CreateContext(new Dictionary<string, ClaimsPrincipal>
        {
            [ServerAppAuthenticationSchemes.Human] = unapprovedPrincipal
        });
        unapprovedContext.Request.QueryString = new QueryString("?repository=owner%2Frepo");
        Assert(!await authorizer.CanReadAsync(unapprovedContext, CancellationToken.None),
            "A mapped but non-allowlisted ProfileId was granted approval queue access.");

        var expired = HumanApprovalRequest.Create(
            "approval-expired", "task-expired", "correlation-expired", "turn-expired", "owner/repo",
            new string('b', 40), "headless-ai", "introduce-candidate",
            "Expired candidate", "Approval has expired.", "{\"candidateSha\":\"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\"}",
            now.AddHours(-2), now.AddHours(-1));
        approvals.Store.Create(expired);
        Assert(!await authorizer.CanDecideAsync(context, "approval-expired", CancellationToken.None),
            "Expired human approval was accepted.");

        var wrongRepository = HumanApprovalRequest.Create(
            "approval-wrong-repo", "task-other", "correlation-other", "turn-other", "owner/other",
            new string('c', 40), "headless-ai", "introduce-candidate",
            "Wrong repository", "Repository is not enrolled.", "{\"candidateSha\":\"cccccccccccccccccccccccccccccccccccccccc\"}",
            now.AddMinutes(-1), now.AddMinutes(30));
        approvals.Store.Create(wrongRepository);
        Assert(!await authorizer.CanDecideAsync(context, "approval-wrong-repo", CancellationToken.None),
            "Human approval for an unenrolled repository was accepted.");

        var alreadyDecided = HumanApprovalRequest.Create(
            "approval-replayed", "task-replayed", "correlation-replayed", "turn-replayed", "owner/repo",
            new string('d', 40), "headless-ai", "introduce-candidate",
            "Already decided", "Approval was already consumed.", "{\"candidateSha\":\"dddddddddddddddddddddddddddddddddddddddd\"}",
            now.AddMinutes(-1), now.AddMinutes(30));
        approvals.Store.Create(alreadyDecided);
        approvals.Store.Decide("approval-replayed", HumanApprovalStatus.Approved,
            profileId.ToString(), "approved in test", now);
        Assert(!await authorizer.CanDecideAsync(context, "approval-replayed", CancellationToken.None),
            "A previously decided approval was replayed.");
    }

    private static IConfiguration CreateConfiguration(ProfileId allowedProfile, string? directory = null)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerApp:Authentication:Human:Authority"] = "https://human.example",
            ["ServerApp:Authentication:Human:Audience"] = "serverapp-human",
            ["ServerApp:Authentication:Human:ReadScope"] = "approvals:read",
            ["ServerApp:Authentication:Human:DecideScope"] = "approvals:decide",
            ["ServerApp:Authentication:Human:AllowedApproverProfileIds:0"] = allowedProfile.Value.ToString("D"),
            ["ServerApp:Authentication:Human:AllowedRepositories:0"] = "owner/repo",
            ["ServerApp:Authentication:CiAiProducer:Authority"] = "https://machine.example",
            ["ServerApp:Authentication:CiAiProducer:Audience"] = "serverapp-ci",
            ["ServerApp:Authentication:CiAiProducer:Issuer"] = "https://machine.example",
            ["ServerApp:Authentication:CiAiProducer:Subject"] = "repo:owner/ci",
            ["ServerApp:Authentication:CiAiProducer:Repository"] = "owner/ci",
            ["ServerApp:Authentication:CiAiProducer:RequiredScope"] = "artifacts:write",
            ["ServerApp:Authentication:CiAiProducer:RegisteredSenderIdentity"] = "ciai-production",
            ["ServerApp:Storage:ProfileIdentityBindingsDirectory"] = directory ?? Path.Combine(Path.GetTempPath(), "serverapp-identity-" + Guid.NewGuid().ToString("N")),
            ["ServerApp:Storage:HumanApprovalQueueJournalPath"] = directory is null
                ? Path.Combine(Path.GetTempPath(), "serverapp-approvals-" + Guid.NewGuid().ToString("N") + ".jsonl")
                : Path.Combine(directory, "approvals.jsonl")
        }).Build();

    private static ClaimsPrincipal Principal(string issuer, string subject, string? repository, string scope)
    {
        var claims = new List<Claim>
        {
            new(ServerAppAuthenticationSchemes.ExternalIssuerClaim, issuer),
            new(ServerAppAuthenticationSchemes.ExternalSubjectClaim, subject),
            new("scope", scope)
        };
        if (repository is not null)
            claims.Add(new Claim("repository", repository));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "contract-oidc"));
    }

    private static DefaultHttpContext CreateContext(IReadOnlyDictionary<string, ClaimsPrincipal> principals)
    {
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection()
            .AddSingleton<IAuthenticationService>(new FakeAuthenticationService(principals))
            .BuildServiceProvider();
        return context;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private static async Task AssertThrowsAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private sealed class FakeAuthenticationService(
        IReadOnlyDictionary<string, ClaimsPrincipal> principals) : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            if (scheme is not null && principals.TryGetValue(scheme, out var principal))
                return Task.FromResult(AuthenticateResult.Success(
                    new AuthenticationTicket(principal, scheme)));
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
            => Task.CompletedTask;
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "ServerApp.Oidc." + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (DirectoryNotFoundException) { }
        }
    }
}
