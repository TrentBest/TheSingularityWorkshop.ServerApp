using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ServerApp.ExecutionHost;
using TheSingularityWorkshop.CiAi;
using TheSingularityWorkshop.Execution;

internal static class ServerAppCiAiEvidenceHostContractChecks
{
    private static readonly DateTimeOffset Created =
        new(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);

    public static async Task RunAsync()
    {
        using var directory = new TemporaryDirectory();
        var mappingPath = Path.Combine(directory.Path, "mappings.jsonl");
        var receiptPath = Path.Combine(directory.Path, "receipts.jsonl");
        var packetPath = Path.Combine(directory.Path, "packets.jsonl");
        var mappings = CreateMappings(mappingPath);
        var receipts = new JsonlCiAiArtifactNoticeReceiptLedger(receiptPath);
        var dependencies = new FakeDependencies();
        var host = CreateHost(mappings, receipts, packetPath, dependencies);

        var persistedMapping = mappings.Get("request-1").Mapping;
        Console.WriteLine($"DEBUG mapping provider={persistedMapping.ProviderIdentity}; operation={persistedMapping.OperationId}; idempotency={persistedMapping.IdempotencyKey}");
        var body = Payload(providerRepository: "TrentBest/TheSingularityWorkshop.CiAi");
        using (var debugDocument = JsonDocument.Parse(body))
        {
            var debugManifest = debugDocument.RootElement.GetProperty("manifest");
            Console.WriteLine($"DEBUG notice operation={debugManifest.GetProperty("operationId").GetString()}; idempotency={debugManifest.GetProperty("idempotencyKey").GetString()}");
        }
        var authenticator = new TestAuthenticator("ciai-production");
        var first = await host.AcceptNoticeAsync(body, authenticator, Created.AddMinutes(3));

        Assert(first.Outcome == CiAiArtifactNoticeReceiptOutcome.Accepted,
            "ServerApp did not durably accept a valid producer notice.");
        Assert(first.ValidatedNotice.Request.Mapping.Repository == "TrentBest/TargetRepo",
            "Notice routing did not resolve the persisted target repository.");
        Assert(first.Receipt.PayloadSha256 == Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(),
            "Receipt digest does not cover the exact original request bytes.");
        Assert(receipts.GetAll().Count == 1, "Notice receipt was not durably persisted.");
        Assert(dependencies.NetworkCalls == 0,
            "Notice receipt unexpectedly retrieved artifacts or advanced provider evidence acceptance.");

        var retry = await host.AcceptNoticeAsync(body, authenticator, Created.AddMinutes(4));
        Assert(retry.Outcome == CiAiArtifactNoticeReceiptOutcome.Duplicate,
            "Exact notice retry was not idempotent.");
        Assert(retry.Receipt.ReceiptId == first.Receipt.ReceiptId,
            "Exact retry did not preserve the original receipt identity.");
        Assert(receipts.GetAll().Count == 1, "Duplicate delivery created a second receipt.");

        var wrongProducerRepositoryPath = Path.Combine(directory.Path, "wrong-producer-receipts.jsonl");
        var wrongProducerReceipts = new JsonlCiAiArtifactNoticeReceiptLedger(wrongProducerRepositoryPath);
        var wrongProducerHost = CreateHost(
            CreateMappings(Path.Combine(directory.Path, "wrong-producer-mappings.jsonl")),
            wrongProducerReceipts,
            Path.Combine(directory.Path, "wrong-producer-packets.jsonl"),
            new FakeDependencies());
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => wrongProducerHost.AcceptNoticeAsync(
                Payload(providerRepository: "TrentBest/TargetRepo"),
                authenticator, Created.AddMinutes(3)),
            "A notice claiming the candidate target repository as the producer repository was accepted.");
        Assert(wrongProducerReceipts.GetAll().Count == 0,
            "A wrong producer repository created a durable receipt.");

        var wrongSenderPath = Path.Combine(directory.Path, "wrong-sender-receipts.jsonl");
        var wrongSenderReceipts = new JsonlCiAiArtifactNoticeReceiptLedger(wrongSenderPath);
        var wrongSenderHost = CreateHost(
            CreateMappings(Path.Combine(directory.Path, "wrong-sender-mappings.jsonl")),
            wrongSenderReceipts,
            Path.Combine(directory.Path, "wrong-sender-packets.jsonl"),
            new FakeDependencies());
        await AssertThrowsAsync<UnauthorizedAccessException>(
            () => wrongSenderHost.AcceptNoticeAsync(
                body, new TestAuthenticator("unregistered-sender"), Created.AddMinutes(3)),
            "An unregistered producer identity was accepted.");
        Assert(wrongSenderReceipts.GetAll().Count == 0,
            "An unauthenticated sender created a durable receipt.");

        Console.WriteLine("PASS ServerApp CiAi host: exact producer/target separation, authenticated durable receipt, duplicate idempotency, and receipt/evidence separation.");
    }

    private static JsonlCiAiRequestTaskMappingJournal CreateMappings(string path)
    {
        var journal = new JsonlCiAiRequestTaskMappingJournal(path);
        var mapping = new CiAiRequestTaskMapping(
            1, "request-1", "operation-1", "idempotency-1", "task-1", "correlation-1",
            "TrentBest/TargetRepo", "refs/heads/feature/task-1", new string('a', 40),
            ".github/workflows/build.yml", "refs/heads/development", new string('b', 40),
            "Build", "Resolve candidate", "Verify candidate", "ciai-production",
            "https://artifacts.example.test/",
            "https://ciai.example.test/api/v1/integrations/ciai/artifact-receipts",
            "ciai-ack-profile", Created, Created.AddHours(2))
        {
            JobKey = "build",
            SourceArtifactName = "ci-artifacts"
        };
        journal.CreateDispatchIntent(mapping);
        journal.BindRun("request-1", new CiAiDispatchRunBinding(
            12345, 1, mapping.Repository, mapping.WorkflowPath, mapping.TrustedWorkflowRef,
            mapping.TrustedWorkflowSha, mapping.CandidateRef, mapping.CandidateSha,
            "workflow_dispatch", Created.AddMinutes(1)), Created.AddMinutes(1));
        return journal;
    }

    private static byte[] Payload(string providerRepository)
    {
        var manifest = new Dictionary<string, object?>
        {
            ["requestId"] = "request-1",
            ["operationId"] = "operation-1",
            ["idempotencyKey"] = "idempotency-1",
            ["providerRepository"] = providerRepository,
            ["capabilityId"] = "workflow-evidence",
            ["capabilityVersion"] = "1",
            ["implementationRevision"] = new string('b', 40),
            ["artifactId"] = "artifact-123",
            ["artifactVersion"] = "1",
            ["mediaType"] = "application/json",
            ["sizeBytes"] = 1024,
            ["retrievalUri"] = "https://artifacts.example.test/immutable/evidence.json",
            ["digest"] = new string('d', 64),
            ["expiresAt"] = Created.AddHours(1),
            ["sourceSha"] = new string('a', 40),
            ["clientIdentity"] = "foundry-production",
            ["providerRunId"] = "12345"
        };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            contractVersion = 1,
            noticeId = "notice-1",
            recipientIdentity = "foundry-production",
            notifiedAt = "2026-10-31T00:02:00Z",
            manifest
        }));
    }

    private static ServerAppCiAiEvidenceHost CreateHost(
        JsonlCiAiRequestTaskMappingJournal mappings,
        JsonlCiAiArtifactNoticeReceiptLedger receipts,
        string packetPath,
        FakeDependencies dependencies)
    {
        var profile = new CiWorkflowObserverProfile(
            "execution-fsm-api-probe-v1",
            ".github/workflows/build.yml",
            "ciai-workflow-provenance-{attempt}",
            "ciai-test-results-{attempt}",
            "workflow-provenance.json",
            "results.trx",
            "GitHub Actions",
            "build",
            "Build");
        return new ServerAppCiAiEvidenceHost(
            mappings,
            receipts,
            dependencies,
            "foundry-production",
            "TrentBest/TheSingularityWorkshop.CiAi",
            dependencies,
            dependencies,
            dependencies,
            new JsonlCiAiWorkflowEvidencePacketStore(packetPath),
            profile);
    }

    private static async Task AssertThrowsAsync<TException>(Func<Task> action, string message)
        where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class TestAuthenticator(string senderIdentity) : ICiAiArtifactNoticeAuthenticator
    {
        public ValueTask<string> AuthenticateSenderAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(senderIdentity);
        }
    }

    private sealed class FakeDependencies :
        ICiAiArtifactTransport,
        IExecutionCiAiProviderRunObserver,
        IGitHubActionsArtifactArchiveDownloader,
        IGitHubActionsWorkflowDefinitionReader
    {
        public int NetworkCalls { get; private set; }

        public ValueTask<CiAiArtifactTransportResponse> GetAsync(
            Uri validatedRetrievalUri, CancellationToken cancellationToken)
        {
            NetworkCalls++;
            throw new InvalidOperationException("Notice-only acceptance must not retrieve artifact bytes.");
        }

        public Task<ExecutionObservedCiAiProviderRun> ObserveAsync(
            CiAiRequestTaskMappingSnapshot request,
            CiWorkflowObserverProfile observerProfile,
            DateTimeOffset observedAt,
            CancellationToken cancellationToken = default)
        {
            NetworkCalls++;
            throw new InvalidOperationException("Notice-only acceptance must not observe provider runs.");
        }

        public Task<ReadOnlyMemory<byte>> DownloadAsync(
            CiProviderArtifactObservation artifact,
            string repository,
            long runId,
            string expectedHeadSha,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            NetworkCalls++;
            throw new InvalidOperationException("Notice-only acceptance must not download provider artifacts.");
        }

        public Task<ReadOnlyMemory<byte>> ReadAsync(
            string repository,
            string workflowPath,
            string commitSha,
            CancellationToken cancellationToken = default)
        {
            NetworkCalls++;
            throw new InvalidOperationException("Notice-only acceptance must not read workflow bytes.");
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "ServerApp.CiAiHost." + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (DirectoryNotFoundException) { }
        }
    }
}
