using ServerApp.ExecutionHost;

internal static class RepositoryLlmLifecycleContractChecks
{
    public static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "serverapp-repository-llm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "lifecycle.jsonl");
        var now = DateTimeOffset.Parse("2026-11-29T22:00:00Z");
        const string repository = "owner/repo";
        const string candidate = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        try
        {
            var journal = new JsonlRepositoryLlmLifecycleJournal(path);
            var staleJournal = new JsonlRepositoryLlmLifecycleJournal(path);
            Assert(journal.InitializeDormant(repository, now).State == RepositoryLlmState.Dormant,
                "repository must begin dormant");
            Assert(journal.StartDevelopment(repository, now.AddMinutes(1)).State == RepositoryLlmState.Developing,
                "only an explicit host start should enter development");
            Assert(staleJournal.Get(repository).State == RepositoryLlmState.Developing,
                "a second journal instance must reload the latest durable state before reads");
            AssertThrows<InvalidOperationException>(() =>
                staleJournal.StartDevelopment(repository, now.AddMinutes(2)));

            var expected = new RepositoryLlmExpectedResponse(
                "request-1", "task-1", candidate, "turn-1", "headlessai.response.v1",
                now.AddMinutes(2), now.AddHours(1));
            var awaiting = journal.PersistExpectedResponseBeforeSend(repository, expected, now.AddMinutes(2));
            Assert(awaiting.State == RepositoryLlmState.AwaitingResponse &&
                awaiting.ExpectedResponse == expected,
                "expected response identity must be durably recorded before outbound send");
            AssertThrows<ArgumentOutOfRangeException>(() =>
                journal.TerminateExpectedResponse(repository, expected.RequestId, "malformed", now.AddMinutes(3)));
            AssertThrows<ArgumentOutOfRangeException>(() =>
                journal.TerminateExpectedResponse(repository, expected.RequestId, "policy-denied", now.AddMinutes(3)));
            Assert(journal.Get(repository).State == RepositoryLlmState.AwaitingResponse,
                "unauthenticated malformed/policy-denied labels must not terminate an expected response");

            var wrongRequest = CreateResponse(repository, expected, "request-other", "response-1", now.AddMinutes(3));
            Assert(!journal.TryAcceptExactResponse(repository, wrongRequest, now.AddMinutes(3)),
                "unsolicited request identity must be rejected");
            var wrongCandidate = CreateResponse(repository, expected, expected.RequestId, "response-2", now.AddMinutes(3))
                with { CandidateSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" };
            Assert(!journal.TryAcceptExactResponse(repository, wrongCandidate, now.AddMinutes(3)),
                "candidate mismatch must be rejected");
            Assert(journal.Get(repository).State == RepositoryLlmState.AwaitingResponse,
                "mismatched responses must not change state or trigger processing");

            var exact = CreateResponse(repository, expected, expected.RequestId, "response-accepted", now.AddMinutes(4));
            Assert(journal.TryAcceptExactResponse(repository, exact, now.AddMinutes(4)),
                "exact matching response should enter State 3");
            Assert(!journal.TryAcceptExactResponse(repository, exact, now.AddMinutes(5)),
                "duplicate response must not be admitted twice");

            var replayed = new JsonlRepositoryLlmLifecycleJournal(path);
            Assert(replayed.Get(repository).State == RepositoryLlmState.ProcessingResponse &&
                replayed.Get(repository).AcceptedResponseId == "response-accepted",
                "State 3 and the exact accepted response must survive restart");
            AssertThrows<InvalidOperationException>(() =>
                replayed.CompleteResponseProcessing(repository, "response-other", true, now.AddMinutes(6)));
            Assert(replayed.CompleteResponseProcessing(repository, "response-accepted", true, now.AddMinutes(6))
                .State == RepositoryLlmState.Developing,
                "completed processing should return to State 1");

            var retry = expected with
            {
                RequestId = "request-2",
                TurnId = "turn-2",
                CreatedAt = now.AddMinutes(7),
                ExpiresAt = now.AddHours(2)
            };
            replayed.PersistExpectedResponseBeforeSend(repository, retry, now.AddMinutes(7));
            var cancelled = replayed.TerminateExpectedResponse(
                repository, retry.RequestId, "cancelled", now.AddMinutes(8));
            Assert(cancelled.State == RepositoryLlmState.Developing &&
                cancelled.LastDisposition == "cancelled" &&
                cancelled.ExpectedResponse is null,
                "cancellation must be terminal and clear the outstanding identity");

            var afterCancel = new JsonlRepositoryLlmLifecycleJournal(path);
            Assert(afterCancel.Get(repository).LastDisposition == "cancelled",
                "terminal disposition must survive restart");
            Assert(!afterCancel.TryAcceptExactResponse(
                repository,
                CreateResponse(repository, retry, retry.RequestId, "late-response", now.AddMinutes(9)),
                now.AddMinutes(9)),
                "a response for a cancelled request must remain inadmissible after restart");
            AssertThrows<InvalidOperationException>(() =>
            {
                afterCancel.PersistExpectedResponseBeforeSend(repository, retry, now.AddMinutes(10));
            });
            var newIdentity = retry with { RequestId = "request-3", TurnId = "turn-3" };
            Assert(afterCancel.PersistExpectedResponseBeforeSend(repository, newIdentity, now.AddMinutes(10)).State ==
                RepositoryLlmState.AwaitingResponse,
                "retry must use a new host-owned request identity");

            var expiredPath = Path.Combine(root, "expired.jsonl");
            var expired = new JsonlRepositoryLlmLifecycleJournal(expiredPath);
            expired.InitializeDormant("owner/expired", now);
            expired.StartDevelopment("owner/expired", now.AddMinutes(1));
            var shortWindow = expected with
            {
                RequestId = "expired-request",
                CreatedAt = now.AddMinutes(2),
                ExpiresAt = now.AddMinutes(3)
            };
            expired.PersistExpectedResponseBeforeSend("owner/expired", shortWindow, now.AddMinutes(2));
            AssertThrows<InvalidOperationException>(() =>
                expired.TerminateExpectedResponse(
                    "owner/expired", shortWindow.RequestId, "timeout", now.AddMinutes(2).AddSeconds(30)));
            Assert(expired.Get("owner/expired").State == RepositoryLlmState.AwaitingResponse,
                "a premature timeout must not mutate the outstanding response lifecycle");
            Assert(!expired.TryAcceptExactResponse(
                "owner/expired",
                CreateResponse("owner/expired", shortWindow, shortWindow.RequestId, "late", now.AddMinutes(3)),
                now.AddMinutes(4)),
                "expired response must not be admitted");
            Assert(expired.TerminateExpectedResponse(
                "owner/expired", shortWindow.RequestId, "timeout", now.AddMinutes(4)).LastDisposition == "timeout",
                "timeout must be recorded as a terminal disposition");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static RepositoryLlmResponse CreateResponse(
        string repository,
        RepositoryLlmExpectedResponse expected,
        string requestId,
        string responseId,
        DateTimeOffset receivedAt) =>
        new(repository, requestId, expected.TaskId, expected.CandidateSha, expected.TurnId,
            expected.ResponseSchema, responseId, receivedAt);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException("Expected " + typeof(TException).Name + ".");
    }
}
