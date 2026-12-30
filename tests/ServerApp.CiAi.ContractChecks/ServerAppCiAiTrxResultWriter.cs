using System.Xml.Linq;

public sealed record ServerAppCiAiTrxCheckResult(string Name, bool Passed, string? Error);

public static class ServerAppCiAiTrxResultWriter
{
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static void WriteFromEnvironment(IReadOnlyList<ServerAppCiAiTrxCheckResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var path = Environment.GetEnvironmentVariable("SERVERAPP_TRX_OUTPUT");
        if (string.IsNullOrWhiteSpace(path)) return;
        if (results.Count == 0) throw new InvalidOperationException("Cannot write an empty CiAi contract TRX report.");

        var now = DateTimeOffset.UtcNow;
        var runId = Guid.NewGuid();
        var testListId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var executionIds = results.Select(_ => Guid.NewGuid()).ToArray();
        var testIds = results.Select(result => StableId(result.Name)).ToArray();
        var passed = results.Count(result => result.Passed);
        var failed = results.Count - passed;
        var outcome = failed == 0 ? "Completed" : "Failed";
        var timestamp = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

        var document = new XDocument(
            new XElement(Trx + "TestRun",
                new XAttribute("id", runId),
                new XAttribute("name", "ServerApp CiAi contract checks"),
                new XAttribute("runUser", Environment.UserName),
                new XElement(Trx + "Times",
                    new XAttribute("creation", timestamp),
                    new XAttribute("queuing", timestamp),
                    new XAttribute("start", timestamp),
                    new XAttribute("finish", timestamp)),
                new XElement(Trx + "Results",
                    results.Select((result, index) =>
                        new XElement(Trx + "UnitTestResult",
                            new XAttribute("executionId", executionIds[index]),
                            new XAttribute("testId", testIds[index]),
                            new XAttribute("testName", result.Name),
                            new XAttribute("computerName", Environment.MachineName),
                            new XAttribute("duration", "00:00:00"),
                            new XAttribute("startTime", timestamp),
                            new XAttribute("endTime", timestamp),
                            new XAttribute("testType", "13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b"),
                            new XAttribute("outcome", result.Passed ? "Passed" : "Failed"),
                            new XAttribute("testListId", testListId),
                            result.Passed ? null : new XElement(Trx + "Output",
                                new XElement(Trx + "ErrorInfo",
                                    new XElement(Trx + "Message", result.Error ?? "Contract check failed.")))))),
                new XElement(Trx + "TestDefinitions",
                    results.Select((result, index) =>
                        new XElement(Trx + "UnitTest",
                            new XAttribute("name", result.Name),
                            new XAttribute("id", testIds[index]),
                            new XElement(Trx + "Execution", new XAttribute("id", executionIds[index])),
                            new XElement(Trx + "TestMethod",
                                new XAttribute("codeBase", "ServerApp.CiAi.ContractChecks.dll"),
                                new XAttribute("adapterTypeName", "ServerApp contract harness"),
                                new XAttribute("className", "ServerAppCiAiContractChecks"),
                                new XAttribute("name", result.Name))))),
                new XElement(Trx + "TestEntries",
                    results.Select((_, index) =>
                        new XElement(Trx + "TestEntry",
                            new XAttribute("testId", testIds[index]),
                            new XAttribute("executionId", executionIds[index]),
                            new XAttribute("testListId", testListId)))),
                new XElement(Trx + "TestLists",
                    new XElement(Trx + "TestList",
                        new XAttribute("name", "All contract checks"),
                        new XAttribute("id", testListId))),
                new XElement(Trx + "ResultSummary",
                    new XAttribute("outcome", outcome),
                    new XElement(Trx + "Counters",
                        new XAttribute("total", results.Count),
                        new XAttribute("executed", results.Count),
                        new XAttribute("passed", passed),
                        new XAttribute("failed", failed),
                        new XAttribute("error", 0),
                        new XAttribute("timeout", 0),
                        new XAttribute("aborted", 0),
                        new XAttribute("inconclusive", 0),
                        new XAttribute("notExecuted", 0)))));

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        document.Save(fullPath);
    }

    private static Guid StableId(string value)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16));
    }
}
