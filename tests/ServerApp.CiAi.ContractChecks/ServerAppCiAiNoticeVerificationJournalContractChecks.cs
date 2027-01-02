using System.Security.Cryptography;
using System.Text;
using ServerApp.CiAi;
using TheSingularityWorkshop.Execution;

public static class ServerAppCiAiNoticeVerificationJournalContractChecks
{
    public static Task JournalPersistsExactReceiptIdentityAndTerminalOutcomes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "serverapp-verification-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "verification.jsonl");
            var payload = "{\"noticeId\":\"notice-1\",\"manifest\":{\"idempotencyKey\":\"key-1\"}}";
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
            var acceptedAt = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var receipt = new CiAiArtifactNoticeReceipt(
                1, "receipt-1", "ciai", "notice-1", "key-1", digest, payload, acceptedAt);
            var journal = new JsonlServerAppCiAiNoticeVerificationJournal(path);
            var pending = journal.Enqueue(receipt, acceptedAt);
            Assert(pending.State == ServerAppCiAiNoticeVerificationState.Pending, "Receipt was not enqueued as pending.");
            Assert(journal.Enqueue(receipt, acceptedAt).ReceiptId == pending.ReceiptId, "Exact enqueue replay changed receipt identity.");
            AssertThrows<UnauthorizedAccessException>(() =>
                journal.MarkVerified("receipt-1", new string('0', 64), "admission-1", acceptedAt.AddSeconds(1)));

            var retry = journal.MarkRetryableFailure(
                "receipt-1", digest, "temporary provider outage", acceptedAt.AddSeconds(2));
            Assert(retry.State == ServerAppCiAiNoticeVerificationState.RetryableFailure && retry.AttemptCount == 1,
                "Retryable failure did not advance the attempt count.");
            var replayed = new JsonlServerAppCiAiNoticeVerificationJournal(path);
            Assert(replayed.GetAll().Single().State == ServerAppCiAiNoticeVerificationState.RetryableFailure,
                "Retryable state did not survive journal replay.");

            var verified = replayed.MarkVerified(
                "receipt-1", digest, "admission-1", acceptedAt.AddSeconds(3));
            Assert(verified.State == ServerAppCiAiNoticeVerificationState.Verified &&
                   verified.AdmissionId == "admission-1", "Verified transition did not bind the admission identity.");
            var finalReplay = new JsonlServerAppCiAiNoticeVerificationJournal(path);
            Assert(finalReplay.GetAll().Single().State == ServerAppCiAiNoticeVerificationState.Verified,
                "Verified state did not survive journal replay.");
            Assert(finalReplay.MarkVerified("receipt-1", digest, "admission-1", acceptedAt.AddSeconds(4)).AdmissionId == "admission-1",
                "Exact verified replay changed the admission identity.");
            AssertThrows<InvalidOperationException>(() =>
                finalReplay.MarkVerified("receipt-1", digest, "admission-substitute", acceptedAt.AddSeconds(4)));
            AssertThrows<InvalidOperationException>(() =>
                finalReplay.MarkRejected("receipt-1", digest, "late rejection", acceptedAt.AddSeconds(4)));
            return Task.CompletedTask;
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }
}
