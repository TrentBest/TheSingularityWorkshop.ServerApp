using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Authorization;
using ServerApp.Authentication;
using ServerApp.CiAi;
using ServerApp.Host;
using Microsoft.Extensions.Configuration;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

var tests = new (string Name, Func<Task> Run)[]
{
    ("ServerApp observer profile matches the exact CI producer artifact contract", ServerAppObserverProfileMatchesProducer),
    ("absent provider policy keeps host staging disabled", ServerAppCiAiHostOptionsContractChecks.AbsentConfigurationKeepsProviderStagingDisabled),
    ("complete provider policy binds the verified development profile", ServerAppCiAiHostOptionsContractChecks.CompleteConfigurationBindsTheVerifiedDevelopmentProfile),
    ("partial and unsafe provider policy fails closed", ServerAppCiAiHostOptionsContractChecks.PartialAndUnsafeConfigurationFailsClosed),
    ("absent Execution host policy keeps task acceptance disabled", ServerAppCiAiExecutionHostOptionsContractChecks.AbsentExecutionConfigurationKeepsAcceptanceDisabled),
    ("complete Execution host policy binds distinct durable stores", ServerAppCiAiExecutionHostOptionsContractChecks.CompleteExecutionConfigurationBindsDistinctDurableStores),
    ("partial, unsafe, colliding, or unbound Execution policy fails closed", ServerAppCiAiExecutionHostOptionsContractChecks.PartialUnsafeOrCollidingExecutionConfigurationFailsClosed),
    ("explicit provider policy registers read-only staging without approval or execution", ServerAppCiAiHostCompositionContractChecks.RegistersOnlyReadOnlyStagingWhenPolicyIsExplicit),
    ("complete owner Execution policy composes approval/apply services without task mutation", ServerAppCiAiHostCompositionContractChecks.RegistersExecutionAcceptanceOnlyWithCompleteOwnerPolicy),
    ("provider observer rejects malformed exact-run identity before credential access", ServerAppCiAiProviderObservationContractChecks.RejectsMalformedIdentityBeforeCredentialAccess),
    ("provider event ref must match the persisted dispatch candidate", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsMismatchedProviderEventRef),
    ("provider evidence staging resolves the exact durable dispatch and is replay-safe", ServerAppCiAiProviderEvidenceCompositionContractChecks.StagesProviderEvidenceFromExactPersistedRun),
    ("host trust baseline mismatch rejects staging before provider access", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsHostTrustBaselineMismatchBeforeProviderAccess),
    ("unbound dispatch is rejected before provider access", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsUnboundDispatchBeforeProviderAccess),
    ("workflow bytes bound to a different immutable revision are rejected", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsWorkflowBytesBoundToWrongRevision),
    ("human approval ledger binds the exact packet and survives replay", ServerAppCiAiProviderEvidenceCompositionContractChecks.HumanApprovalLedgerBindsExactPacketAndReplays),
    ("untrusted workflow evidence cannot receive human approval", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsHumanApprovalWithoutTrustedWorkflowDecision),
    ("approved evidence is revalidated against current workflow trust before apply", ServerAppCiAiProviderEvidenceCompositionContractChecks.PreviouslyApprovedEvidenceIsRejectedAfterWorkflowTrustChanges),
    ("human OIDC scopes gate exact-digest evidence application", ServerAppCiAiProviderEvidenceCompositionContractChecks.ApprovalCoordinatorRequiresHumanScopesAndAppliesOnlyApprovedDigest),
    ("GitHub workflow reader verifies exact immutable revisions and Git blob SHA", GitHubApiServerAppCiAiWorkflowDefinitionReaderContractChecks.ReadsExactImmutableWorkflowDefinitionsAndVerifiesBlobSha),
    ("GitHub workflow reader rejects wrong blob SHA and redirects", GitHubApiServerAppCiAiWorkflowDefinitionReaderContractChecks.RejectsWrongGitBlobShaAndRedirects),
    ("GitHub workflow reader rejects unsafe paths and oversized files", GitHubApiServerAppCiAiWorkflowDefinitionReaderContractChecks.RejectsUnsafePathAndOversizedWorkflowBeforeAdmission),
    ("CiAi provenance and protected workflow compose into an exact V1 packet", ServerAppCiAiProviderEvidenceCompositionContractChecks.ComposesTrustedV1Packet),
    ("durable evidence admission is idempotent and replay-safe", ServerAppCiAiProviderEvidenceCompositionContractChecks.DurableAdmissionIsIdempotentAndReplaySafe),
    ("protected workflow content mismatch remains untrusted", ServerAppCiAiProviderEvidenceCompositionContractChecks.WorkflowContentMismatchRemainsUntrusted),
    ("TRX with failed tests rejects evidence packet composition", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsFailedTestResults),
    ("provider pull-request identity mismatch rejects packet composition", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsMismatchedPullRequestIdentity),
    ("malformed provenance archive rejects packet composition", ServerAppCiAiProviderEvidenceCompositionContractChecks.RejectsMalformedProvenanceArchive),
    ("CiAi workflow-evidence notice capability is the canonical V1 contract", NoticeCapabilityIsV1),
    ("host configuration requires loopback binding and distinct durable journals", HostConfigurationIsLoopbackOnly),
    ("HTTP endpoint enforces producer authorization metadata and bounded receipt statuses", HttpEndpointEnforcesBoundary),
    ("full authentication and authorization middleware protects durable producer ingress", HttpEndpointEnforcesMiddlewarePipeline),
    ("authenticated run-bound notice persists as pending independent verification", AcceptsAndPersistsNotice),
    ("exact notice retry returns the original durable receipt", ExactRetryIsIdempotent),
    ("same idempotency identity with changed payload is a conflict", ChangedPayloadConflicts),
    ("unregistered producer is rejected before receipt persistence", RejectsUnregisteredProducer),
    ("manifest repository, source, run, and origin must match the dispatch mapping", RejectsMismatchedManifest),
    ("credential-bearing retrieval query is rejected before exact-body persistence", RejectsCredentialBearingUrl),
    ("oversized and expired artifacts are rejected before receipt persistence", RejectsOversizedAndExpiredArtifacts),
    ("unbound dispatch intent cannot receive an artifact notice", RejectsUnboundDispatch),
    ("duplicate JSON properties are rejected before receipt persistence", RejectsDuplicateProperties),
    ("notice verification journal persists exact receipt identity and replay-safe outcomes", ServerAppCiAiNoticeVerificationJournalContractChecks.JournalPersistsExactReceiptIdentityAndTerminalOutcomes),
    ("notice verification binary codec is deterministic, bounded, and rejects malformed bytes", ServerAppCiAiNoticeVerificationRecordBinaryCodecContractChecks.RoundTripsCanonicalRecordsAndRejectsMalformedBytes)
};

var failures = new List<string>();
var trxResults = new List<ServerAppCiAiTrxCheckResult>();
foreach (var test in tests)
{
    try
    {
        await test.Run();
        trxResults.Add(new ServerAppCiAiTrxCheckResult(test.Name, true, null));
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{test.Name}: {exception}");
        trxResults.Add(new ServerAppCiAiTrxCheckResult(test.Name, false, exception.Message));
        Console.WriteLine($"FAIL {test.Name}: {exception.Message}");
    }
}
ServerAppCiAiTrxResultWriter.WriteFromEnvironment(trxResults);
if (failures.Count > 0)
{
    Console.Error.WriteLine($"{failures.Count} CiAi notice contract check(s) failed.");
    Environment.ExitCode = 1;
}
else
{
    Console.WriteLine($"All {tests.Length} CiAi notice contract checks passed.");
}


static Task ServerAppObserverProfileMatchesProducer()
{
    var profile = ServerAppCiAiObserverProfiles.Development;
    Assert(profile.Id == "serverapp-development-v1" &&
        profile.WorkflowPath == ".github/workflows/ci.yml" &&
        profile.ProvenanceArtifactName(42, 3) == "serverapp-workflow-provenance-42-3" &&
        profile.TestArtifactName(42, 3) == "serverapp-test-results-42-3" &&
        profile.ProvenanceEntryName == "workflow-provenance.json" &&
        profile.TrxEntryName == "results.trx" &&
        profile.TestProviderLabel == "ServerApp CiAi contract checks" &&
        profile.RequiredJobKey == "build-and-contract-checks" &&
        profile.RequiredJobName == "build-and-contract-checks",
        "ServerApp observer profile drifted from the exact workflow producer artifact/job contract.");
    return Task.CompletedTask;
}

static Task NoticeCapabilityIsV1()
{
    Assert(CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId == "ciai.workflow-evidence",
        "ServerApp is not bound to the canonical CiAi workflow-evidence capability.");
    Assert(CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityVersion == "1",
        "ServerApp is not bound to the canonical V1 workflow-evidence notice contract.");
    Assert(CiWorkflowEvidenceExecutionNoticeEnqueuer.MediaType == "application/json",
        "ServerApp is not bound to the canonical workflow-evidence JSON media type.");
    Assert(ServerAppCiAiArtifactNoticeEndpoint.Contract == ExecutionArtifactReadyNoticeClient.Contract,
        "ServerApp ingress receipt contract drifted from the canonical CiAi sender.");
    Assert(ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute == ExecutionArtifactReadyNoticeClient.EndpointPath,
        "ServerApp ingress route drifted from the canonical CiAi sender.");
    return Task.CompletedTask;
}

static Task HostConfigurationIsLoopbackOnly()
{
    using var directory = new TemporaryDirectory();
    var mappingPath = Path.Combine(directory.Path, "mappings.jsonl");
    var receiptPath = Path.Combine(directory.Path, "receipts.jsonl");
    var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerApp:Hosting:LoopbackAddress"] = "127.0.0.1",
            ["ServerApp:Hosting:Port"] = "5080",
            ["ServerApp:CiAi:RequestTaskMappingJournalPath"] = mappingPath,
            ["ServerApp:CiAi:NoticeReceiptLedgerPath"] = receiptPath,
            ["ServerApp:CiAi:ReceiverIdentity"] = "serverapp-production",
            ["ServerApp:CiAi:MaximumArtifactBytes"] = "1048576",
            ["ServerApp:CiAi:ClockSkewSeconds"] = "30"
        })
        .Build();

    var options = ServerAppHostOptions.FromConfiguration(configuration);
    Assert(options.ListenUrl == "http://127.0.0.1:5080",
        "Host did not produce the expected loopback-only listener URL.");
    Assert(options.MaximumArtifactBytes == 1_048_576,
        "Host did not preserve the configured artifact byte bound.");
    Assert(options.ClockSkew == TimeSpan.FromSeconds(30),
        "Host did not preserve the configured clock-skew bound.");

    configuration["ServerApp:Hosting:LoopbackAddress"] = "0.0.0.0";
    AssertThrows<InvalidOperationException>(
        () => ServerAppHostOptions.FromConfiguration(configuration),
        "Host accepted a wildcard listener address.");

    configuration["ServerApp:Hosting:LoopbackAddress"] = "127.0.0.1";
    configuration["ServerApp:CiAi:NoticeReceiptLedgerPath"] = mappingPath;
    AssertThrows<InvalidOperationException>(
        () => ServerAppHostOptions.FromConfiguration(configuration),
        "Host accepted one journal path for both dispatch mappings and notice receipts.");

    return Task.CompletedTask;
}

static async Task HttpEndpointEnforcesBoundary()
{
    using var fixture = CreateFixture();
    var builder = WebApplication.CreateBuilder();
    await using var app = builder.Build();
    app.MapServerAppCiAiArtifactNoticeReceiver(fixture.Receiver);
    var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
        .OfType<RouteEndpoint>()
        .Single(route => route.RoutePattern.RawText == ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute);

    var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Single();
    Assert(authorization.AuthenticationSchemes == ServerAppAuthenticationSchemes.CiAiProducer,
        "HTTP notice endpoint did not require the dedicated producer authentication scheme.");

    async Task<(int Status, string Body)> Send(byte[] body, string contentType = "application/json")
    {
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = "POST";
        context.Request.Path = ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute;
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(body);
        context.Response.Body = new MemoryStream();
        var requestDelegate = endpoint.RequestDelegate
            ?? throw new InvalidOperationException("Mapped HTTP endpoint did not expose a request delegate.");
        await requestDelegate(context);
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return (context.Response.StatusCode, await reader.ReadToEndAsync());
    }

    var payload = CreateNoticeBytes(fixture);
    using var noticeJson = JsonDocument.Parse(payload);
    var expectedNoticeId = noticeJson.RootElement.GetProperty("noticeId").GetString();
    var expectedIdempotencyKey = noticeJson.RootElement.GetProperty("manifest").GetProperty("idempotencyKey").GetString();
    var accepted = await Send(payload);
    Assert(accepted.Status == StatusCodes.Status202Accepted,
        "First HTTP notice did not return 202 after durable receipt.");
    using (var acceptedJson = JsonDocument.Parse(accepted.Body))
    {
        var root = acceptedJson.RootElement;
        Assert(root.GetProperty("contract").GetString() == ServerAppCiAiArtifactNoticeEndpoint.Contract,
            "HTTP receipt did not use the canonical Execution ingress contract.");
        Assert(root.GetProperty("noticeId").GetString() == expectedNoticeId,
            "HTTP receipt did not bind the original notice identity.");
        Assert(root.GetProperty("idempotencyKey").GetString() == expectedIdempotencyKey,
            "HTTP receipt did not bind the original idempotency identity.");
        Assert(root.GetProperty("outcome").GetString() == "accepted",
            "First HTTP notice did not report the canonical accepted outcome.");
        Assert(DateTimeOffset.TryParse(root.GetProperty("acceptedAt").GetString(), out _),
            "First HTTP notice did not return its durable acceptance timestamp.");
        Assert(!root.TryGetProperty("disposition", out _),
            "HTTP ingress receipt leaked the host's internal pending-verification projection.");
    }

    string acceptedReceiptId;
    using (var acceptedJson = JsonDocument.Parse(accepted.Body))
        acceptedReceiptId = acceptedJson.RootElement.GetProperty("receiptId").GetString()!;

    var duplicate = await Send(payload);
    Assert(duplicate.Status == StatusCodes.Status200OK,
        "Exact HTTP retry did not return the idempotent duplicate status.");
    using (var duplicateJson = JsonDocument.Parse(duplicate.Body))
    {
        var root = duplicateJson.RootElement;
        Assert(root.GetProperty("outcome").GetString() == "duplicate",
            "Exact HTTP retry did not return the canonical duplicate outcome.");
        Assert(root.GetProperty("receiptId").GetString() == acceptedReceiptId,
            "Exact HTTP retry did not return the original durable receipt identity.");
    }

    var changed = await Send(CreateNoticeBytes(
        fixture, notifiedAt: fixture.Clock.GetUtcNow().AddSeconds(-30)));
    Assert(changed.Status == StatusCodes.Status409Conflict,
        "Changed HTTP payload did not return a conflict.");

    var unsupported = await Send(payload, "text/plain");
    Assert(unsupported.Status == StatusCodes.Status415UnsupportedMediaType,
        "Non-JSON HTTP request was not rejected.");

    var oversized = await Send(new byte[ServerAppCiAiArtifactNoticeEndpoint.MaximumRequestBytes + 1]);
    Assert(oversized.Status == StatusCodes.Status413PayloadTooLarge,
        "Oversized HTTP request was not rejected before receipt parsing.");

    var malformed = await Send(Encoding.UTF8.GetBytes("[]"));
    Assert(malformed.Status == StatusCodes.Status400BadRequest,
        "Malformed HTTP notice did not return a bad-request status.");
}

static async Task HttpEndpointEnforcesMiddlewarePipeline()
{
    using var fixture = CreateFixture();
    var settings = new ServerAppOidcSettings(
        new ServerAppOidcAuthority("https://human.example/", "serverapp-human"),
        new ServerAppOidcAuthority("https://producer.example/", "serverapp-producer"),
        "serverapp.read",
        "serverapp.decide",
        "https://producer.example/",
        "producer-subject",
        fixture.Mapping.Repository,
        "repository",
        "producer:notice",
        "ciai-production",
        new HashSet<TheSingularityWorkshop.Profiles.ProfileId>(),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        Path.Combine(Path.GetTempPath(), "serverapp-unused-profile-bindings"));

    var builder = WebApplication.CreateBuilder();
    builder.WebHost.UseTestServer();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddSingleton(settings);
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = ServerAppAuthenticationSchemes.CiAiProducer;
        options.DefaultChallengeScheme = ServerAppAuthenticationSchemes.CiAiProducer;
    }).AddScheme<AuthenticationSchemeOptions, FixedProducerAuthenticationHandler>(
        ServerAppAuthenticationSchemes.CiAiProducer, _ => { });
    builder.Services.AddAuthorization();

    await using var app = builder.Build();
    app.UseAuthentication();
    app.UseAuthorization();
    var authenticator = new ServerAppOidcCiAiArtifactNoticeAuthenticator(
        app.Services.GetRequiredService<IHttpContextAccessor>(), settings);
    var receiver = new ServerAppCiAiArtifactNoticeReceiver(
        authenticator, fixture.Mappings, fixture.Receipts, fixture.Options, fixture.Clock);
    app.MapServerAppCiAiArtifactNoticeReceiver(receiver);
    await app.StartAsync();

    using var client = app.GetTestClient();
    var payload = CreateNoticeBytes(fixture);

    using (var unauthenticated = await client.PostAsync(
        ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute,
        new ByteArrayContent(payload)))
    {
        Assert(unauthenticated.StatusCode == System.Net.HttpStatusCode.Unauthorized,
            "Unauthenticated producer request passed the full middleware pipeline.");
        Assert(fixture.Receipts.GetAll().Count == 0,
            "Unauthenticated request wrote a durable notice receipt.");
    }

    async Task<HttpResponseMessage> Send(byte[] body, string token)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post, ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute)
        {
            Content = new ByteArrayContent(body)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await client.SendAsync(request);
    }

    using (var invalid = await Send(payload, "invalid-token"))
    {
        Assert(invalid.StatusCode == System.Net.HttpStatusCode.Unauthorized,
            "Invalid producer authentication passed the full middleware pipeline.");
        Assert(fixture.Receipts.GetAll().Count == 0,
            "Invalid producer authentication wrote a durable notice receipt.");
    }

    using var senderHttpClient = new HttpClient(app.GetTestServer().CreateHandler());
    var sender = new ExecutionArtifactReadyNoticeClient(
        senderHttpClient,
        new Uri("https://localhost" + ServerAppCiAiArtifactNoticeEndpoint.DefaultRoute),
        new FixedIngressCredentialProvider());
    var notice = JsonSerializer.Deserialize<ArtifactReadyNotice>(
        payload, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        ?? throw new InvalidOperationException("Test notice could not be deserialized.");

    var firstDelivery = await sender.SendAsync(notice);
    Assert(firstDelivery.Outcome == ExecutionArtifactIngressOutcome.Accepted &&
        firstDelivery.Receipt?.Contract == ExecutionArtifactReadyNoticeClient.Contract,
        "The actual CiAi sender did not accept the ServerApp's canonical ingress receipt.");

    var duplicateDelivery = await sender.SendAsync(notice);
    Assert(duplicateDelivery.Outcome == ExecutionArtifactIngressOutcome.Duplicate &&
        duplicateDelivery.Receipt?.ReceiptId == firstDelivery.Receipt?.ReceiptId,
        "The actual CiAi sender did not accept the original receipt on an exact retry.");

    using (var changed = await Send(
        CreateNoticeBytes(fixture, notifiedAt: fixture.Clock.GetUtcNow().AddSeconds(-30)),
        "test-producer"))
        Assert(changed.StatusCode == System.Net.HttpStatusCode.Conflict,
            "Authenticated changed-payload retry did not return a conflict.");
}

static async Task AcceptsAndPersistsNotice()
{
    using var fixture = CreateFixture();
    var payload = CreateNoticeBytes(fixture);
    var result = await fixture.Receiver.ReceiveAsync(payload);
    Assert(result.Outcome == CiAiArtifactNoticeReceiptOutcome.Accepted, "First receipt was not accepted.");
    Assert(result.Disposition == "pending-independent-verification", "Receipt was misrepresented as accepted evidence.");
    Assert(result.RequestId == fixture.Mapping.RequestId && result.TaskId == fixture.Mapping.TaskId,
        "Receipt lost the persisted request/task identity.");
    Assert(result.RunId == fixture.RunBinding.RunId && result.RunAttempt == fixture.RunBinding.RunAttempt,
        "Receipt lost the exact bound provider run.");
    Assert(fixture.Receipts.GetAll().Count == 1, "Receipt was not durably indexed.");
    Assert(fixture.Receipts.GetAll()[0].PayloadUtf8 == Encoding.UTF8.GetString(payload),
        "Receipt did not preserve the exact request body.");
}

static async Task ExactRetryIsIdempotent()
{
    using var fixture = CreateFixture();
    var payload = CreateNoticeBytes(fixture);
    var first = await fixture.Receiver.ReceiveAsync(payload);
    var second = await fixture.Receiver.ReceiveAsync(payload);
    Assert(first.Outcome == CiAiArtifactNoticeReceiptOutcome.Accepted, "Initial notice was not accepted.");
    Assert(second.Outcome == CiAiArtifactNoticeReceiptOutcome.Duplicate, "Exact retry was not idempotent.");
    Assert(first.ReceiptId == second.ReceiptId, "Exact retry did not return the original receipt.");
    Assert(fixture.Receipts.GetAll().Count == 1, "Exact retry appended a second receipt.");
}

static async Task ChangedPayloadConflicts()
{
    using var fixture = CreateFixture();
    var firstPayload = CreateNoticeBytes(fixture);
    var secondPayload = CreateNoticeBytes(fixture, notifiedAt: fixture.Clock.GetUtcNow().AddSeconds(-30));
    var first = await fixture.Receiver.ReceiveAsync(firstPayload);
    var second = await fixture.Receiver.ReceiveAsync(secondPayload);
    Assert(first.Outcome == CiAiArtifactNoticeReceiptOutcome.Accepted, "Initial notice was not accepted.");
    Assert(second.Outcome == CiAiArtifactNoticeReceiptOutcome.Conflict, "Changed payload reused the same idempotency identity.");
    Assert(fixture.Receipts.GetAll().Count == 1, "Conflicting payload was persisted as a new receipt.");
}

static async Task RejectsUnregisteredProducer()
{
    using var fixture = CreateFixture(senderIdentity: "attacker-service");
    var payload = CreateNoticeBytes(fixture);
    await AssertThrowsAsync<UnauthorizedAccessException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
    Assert(fixture.Receipts.GetAll().Count == 0, "Unregistered producer created a durable receipt.");
}

static async Task RejectsMismatchedManifest()
{
    using (var fixture = CreateFixture())
    {
        var payload = CreateNoticeBytes(fixture, sourceSha: new string('d', 40));
        await AssertThrowsAsync<UnauthorizedAccessException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
        Assert(fixture.Receipts.GetAll().Count == 0, "Wrong candidate SHA created a receipt.");
    }
    using (var fixture = CreateFixture())
    {
        var payload = CreateNoticeBytes(fixture, artifactOrigin: "https://attacker.example/download");
        await AssertThrowsAsync<UnauthorizedAccessException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
        Assert(fixture.Receipts.GetAll().Count == 0, "Unregistered artifact origin created a receipt.");
    }
    using (var fixture = CreateFixture())
    {
        var payload = CreateNoticeBytes(fixture, providerRunId: fixture.RunBinding.RunId + 1);
        await AssertThrowsAsync<UnauthorizedAccessException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
        Assert(fixture.Receipts.GetAll().Count == 0, "Wrong provider run created a receipt.");
    }
}

static async Task RejectsCredentialBearingUrl()
{
    using var fixture = CreateFixture();
    var payload = CreateNoticeBytes(fixture, retrievalQuery: "?sig=temporary-secret");
    await AssertThrowsAsync<InvalidDataException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
    Assert(fixture.Receipts.GetAll().Count == 0, "Credential-bearing retrieval URL was retained in the receipt journal.");
}

static async Task RejectsOversizedAndExpiredArtifacts()
{
    using (var fixture = CreateFixture())
    {
        var payload = CreateNoticeBytes(fixture, sizeBytes: fixture.Options.MaximumArtifactBytes + 1);
        await AssertThrowsAsync<InvalidDataException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
        Assert(fixture.Receipts.GetAll().Count == 0, "Oversized artifact created a receipt.");
    }
    using (var fixture = CreateFixture())
    {
        var payload = CreateNoticeBytes(fixture, expiresAt: fixture.Clock.GetUtcNow().AddMinutes(5));
        fixture.Clock.Advance(TimeSpan.FromMinutes(6));
        await AssertThrowsAsync<InvalidDataException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
        Assert(fixture.Receipts.GetAll().Count == 0, "Expired artifact created a receipt.");
    }
}

static async Task RejectsUnboundDispatch()
{
    using var fixture = CreateFixture(bindRun: false);
    var payload = CreateNoticeBytes(fixture);
    await AssertThrowsAsync<InvalidOperationException>(() => fixture.Receiver.ReceiveAsync(payload).AsTask());
    Assert(fixture.Receipts.GetAll().Count == 0, "Unbound dispatch intent created a receipt.");
}

static async Task RejectsDuplicateProperties()
{
    using var fixture = CreateFixture();
    var payload = Encoding.UTF8.GetString(CreateNoticeBytes(fixture));
    payload = payload.Replace(
        "\"noticeId\":",
        "\"noticeId\":\"attacker-notice\",\"noticeId\":",
        StringComparison.Ordinal);
    await AssertThrowsAsync<InvalidDataException>(() =>
        fixture.Receiver.ReceiveAsync(Encoding.UTF8.GetBytes(payload)).AsTask());
    Assert(fixture.Receipts.GetAll().Count == 0, "Duplicate-property JSON created a receipt.");
}

static Fixture CreateFixture(string senderIdentity = "ciai-production", bool bindRun = true)
{
    var directory = new TemporaryDirectory();
    var now = new DateTimeOffset(2026, 12, 13, 17, 0, 0, TimeSpan.Zero);
    var clock = new ManualTimeProvider(now);
    var mapping = new CiAiRequestTaskMapping(
        CiAiRequestTaskMapping.CurrentSchemaVersion,
        "request-123",
        "operation-123",
        "dispatch-idempotency-123",
        "task-123",
        "correlation-123",
        "TrentBest/ServerApp",
        "refs/heads/feature/candidate",
        new string('a', 40),
        ".github/workflows/ci.yml",
        "refs/heads/development",
        new string('b', 40),
        "Build",
        "Resolve",
        "Verify",
        "ciai-production",
        "https://artifacts.example/",
        "https://api.github.com/repos/TrentBest/ServerApp/dispatches",
        "github-app-profile",
        now.AddMinutes(-10),
        now.AddHours(2));
    var mappings = new JsonlCiAiRequestTaskMappingJournal(Path.Combine(directory.Path, "mappings.jsonl"));
    Assert(mappings.CreateDispatchIntent(mapping) == CiAiRequestMappingAppendOutcome.Appended,
        "Test dispatch intent was not created.");
    var runBinding = new CiAiDispatchRunBinding(
        12345,
        1,
        mapping.Repository,
        mapping.WorkflowPath,
        mapping.TrustedWorkflowRef,
        mapping.TrustedWorkflowSha,
        mapping.CandidateRef,
        mapping.CandidateSha,
        "workflow_dispatch",
        now.AddMinutes(-5));
    if (bindRun)
        Assert(mappings.BindRun(mapping.RequestId, runBinding, now.AddMinutes(-5)) == CiAiRequestMappingAppendOutcome.Appended,
            "Test run binding was not appended.");

    var receipts = new JsonlCiAiArtifactNoticeReceiptLedger(Path.Combine(directory.Path, "receipts.jsonl"));
    var options = new ServerAppCiAiNoticeReceiverOptions("serverapp-production", 1_000_000, TimeSpan.FromSeconds(30));
    var receiver = new ServerAppCiAiArtifactNoticeReceiver(
        new FixedAuthenticator(senderIdentity), mappings, receipts, options, clock);
    return new Fixture(directory, receiver, mappings, receipts, mapping, runBinding, options, clock);
}

static byte[] CreateNoticeBytes(
    Fixture fixture,
    string? sourceSha = null,
    string? artifactOrigin = null,
    string? retrievalQuery = null,
    long? sizeBytes = null,
    DateTimeOffset? expiresAt = null,
    DateTimeOffset? notifiedAt = null,
    long? providerRunId = null)
{
    var identity = new CiAiArtifactDeliveryIdentity(
        fixture.Mapping.RequestId, fixture.Mapping.OperationId, fixture.Mapping.IdempotencyKey);
    var capabilityScope = $"{CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId}:run-{fixture.RunBinding.RunId}:attempt-{fixture.RunBinding.RunAttempt}";
    var idempotencyKey = identity.DeriveIdempotencyKey(capabilityScope);
    var noticeId = "ciai-workflow-evidence-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))).ToLowerInvariant();
    var now = fixture.Clock.GetUtcNow();
    var retrievalUri = new Uri(
        (artifactOrigin ?? "https://artifacts.example/") +
        "download/12345" + (retrievalQuery ?? string.Empty),
        UriKind.Absolute);
    var manifest = new ArtifactManifest(
        fixture.Mapping.RequestId,
        fixture.Mapping.OperationId,
        idempotencyKey,
        fixture.Mapping.Repository,
        CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityId,
        CiWorkflowEvidenceExecutionNoticeEnqueuer.CapabilityVersion,
        fixture.Mapping.TrustedWorkflowSha,
        "artifact-123",
        "v1",
        sourceSha ?? fixture.Mapping.CandidateSha,
        "SHA-256",
        new string('c', 64),
        CiWorkflowEvidenceExecutionNoticeEnqueuer.MediaType,
        sizeBytes ?? 1024,
        retrievalUri,
        now.AddMinutes(-2),
        expiresAt ?? now.AddHours(1),
        "short-lived",
        fixture.Options.ReceiverIdentity,
        providerRunId ?? fixture.RunBinding.RunId);
    var notice = new ArtifactReadyNotice(
        ArtifactReadyNotice.SupportedContractVersion,
        noticeId,
        fixture.Options.ReceiverIdentity,
        manifest,
        notifiedAt ?? now.AddMinutes(-1));
    return JsonSerializer.SerializeToUtf8Bytes(notice, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
{
    try { await action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertThrows<TException>(Action action, string message) where TException : Exception
{
    try { action(); }
    catch (TException) { return; }
    throw new InvalidOperationException(message);
}

sealed class Fixture(
    TemporaryDirectory directory,
    ServerAppCiAiArtifactNoticeReceiver receiver,
    JsonlCiAiRequestTaskMappingJournal mappings,
    JsonlCiAiArtifactNoticeReceiptLedger receipts,
    CiAiRequestTaskMapping mapping,
    CiAiDispatchRunBinding runBinding,
    ServerAppCiAiNoticeReceiverOptions options,
    ManualTimeProvider clock) : IDisposable
{
    public ServerAppCiAiArtifactNoticeReceiver Receiver { get; } = receiver;
    public JsonlCiAiRequestTaskMappingJournal Mappings { get; } = mappings;
    public JsonlCiAiArtifactNoticeReceiptLedger Receipts { get; } = receipts;
    public CiAiRequestTaskMapping Mapping { get; } = mapping;
    public CiAiDispatchRunBinding RunBinding { get; } = runBinding;
    public ServerAppCiAiNoticeReceiverOptions Options { get; } = options;
    public ManualTimeProvider Clock { get; } = clock;
    public void Dispose() => directory.Dispose();
}

sealed class FixedAuthenticator(string senderIdentity) : ICiAiArtifactNoticeAuthenticator
{
    public ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(senderIdentity);
    }
}

sealed class FixedIngressCredentialProvider : IExecutionIngressCredentialProvider
{
    public ValueTask<string> GetBearerTokenAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult("test-producer");
    }
}

sealed class FixedProducerAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authorization))
            return Task.FromResult(AuthenticateResult.NoResult());
        if (!string.Equals(authorization, "Bearer test-producer", StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.Fail("Invalid test producer token."));

        var claims = new[]
        {
            new Claim(ServerAppAuthenticationSchemes.ExternalIssuerClaim, "https://producer.example/"),
            new Claim(ServerAppAuthenticationSchemes.ExternalSubjectClaim, "producer-subject"),
            new Claim("repository", "TrentBest/ServerApp"),
            new Claim("scope", "producer:notice")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(principal, Scheme.Name)));
    }
}

sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Current { get; private set; } = now;
    public override DateTimeOffset GetUtcNow() => Current;
    public void Advance(TimeSpan elapsed) => Current += elapsed;
}

sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory() => Path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "serverapp-ciai-" + Guid.NewGuid().ToString("N"));
    public string Path { get; }
    public void Dispose()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
    }
}
