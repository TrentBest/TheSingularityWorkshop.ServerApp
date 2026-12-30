using Microsoft.Extensions.Configuration;
using ServerApp.CiAi;
using ServerApp.Host;

public static class ServerAppCiAiExecutionHostOptionsContractChecks
{
    public static Task AbsentExecutionConfigurationKeepsAcceptanceDisabled()
    {
        var result = ServerAppCiAiExecutionHostOptions.FromConfiguration(
            new ConfigurationBuilder().Build(), HostOptions(), ProviderOptions());
        if (result is not null)
            throw new InvalidOperationException("Absent execution configuration unexpectedly enabled FSM_Execution acceptance.");
        return Task.CompletedTask;
    }

    public static Task CompleteExecutionConfigurationBindsDistinctDurableStores()
    {
        const string directory = "/var/lib/serverapp";
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Execution:TaskStorePath"] = directory + "/tasks.jsonl",
            ["ServerApp:CiAi:Execution:RepairAttemptJournalPath"] = directory + "/repair-attempts.jsonl",
            ["ServerApp:CiAi:Execution:PacketReceiptStorePath"] = directory + "/packet-receipts.jsonl",
            ["ServerApp:CiAi:Execution:MaximumDurationSeconds"] = "3600"
        });
        var result = ServerAppCiAiExecutionHostOptions.FromConfiguration(
            configuration, HostOptions(), ProviderOptions());
        if (result is null ||
            result.TaskStorePath != directory + "/tasks.jsonl" ||
            result.RepairAttemptJournalPath != directory + "/repair-attempts.jsonl" ||
            result.PacketReceiptStorePath != directory + "/packet-receipts.jsonl" ||
            result.MaximumDuration != TimeSpan.FromHours(1))
            throw new InvalidOperationException("Complete execution policy did not bind its exact durable stores and bounded duration.");
        return Task.CompletedTask;
    }

    public static Task PartialUnsafeOrCollidingExecutionConfigurationFailsClosed()
    {
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Execution:TaskStorePath"] = "/var/lib/serverapp/tasks.jsonl"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Execution:TaskStorePath"] = "/var/lib/serverapp/tasks.jsonl",
            ["ServerApp:CiAi:Execution:RepairAttemptJournalPath"] = "/var/lib/serverapp/repair.jsonl",
            ["ServerApp:CiAi:Execution:PacketReceiptStorePath"] = "/var/lib/serverapp/receipts.jsonl",
            ["ServerApp:CiAi:Execution:MaximumDurationSeconds"] = "86401"
        });
        ExpectInvalid(new Dictionary<string, string?>
        {
            ["ServerApp:CiAi:Execution:TaskStorePath"] = "/var/lib/serverapp/tasks.jsonl",
            ["ServerApp:CiAi:Execution:RepairAttemptJournalPath"] = "/var/lib/serverapp/repair.jsonl",
            ["ServerApp:CiAi:Execution:PacketReceiptStorePath"] = "/var/lib/serverapp/approvals.jsonl",
            ["ServerApp:CiAi:Execution:MaximumDurationSeconds"] = "3600"
        });
        var noProvider = false;
        try
        {
            _ = ServerAppCiAiExecutionHostOptions.FromConfiguration(
                Configuration(new Dictionary<string, string?>
                {
                    ["ServerApp:CiAi:Execution:TaskStorePath"] = "/var/lib/serverapp/tasks.jsonl",
                    ["ServerApp:CiAi:Execution:RepairAttemptJournalPath"] = "/var/lib/serverapp/repair.jsonl",
                    ["ServerApp:CiAi:Execution:PacketReceiptStorePath"] = "/var/lib/serverapp/receipts.jsonl",
                    ["ServerApp:CiAi:Execution:MaximumDurationSeconds"] = "3600"
                }), HostOptions(), null);
        }
        catch (InvalidOperationException) { noProvider = true; }
        if (!noProvider)
            throw new InvalidOperationException("Execution acceptance enabled without provider staging policy.");
        return Task.CompletedTask;
    }

    private static void ExpectInvalid(IReadOnlyDictionary<string, string?> values)
    {
        var rejected = false;
        try
        {
            _ = ServerAppCiAiExecutionHostOptions.FromConfiguration(
                Configuration(values), HostOptions(), ProviderOptions());
        }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected)
            throw new InvalidOperationException("Invalid CiAi execution host configuration was accepted.");
    }

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static ServerAppHostOptions HostOptions() => new(
        "127.0.0.1", 5080,
        "/var/lib/serverapp/mappings.jsonl",
        "/var/lib/serverapp/notices.jsonl",
        "serverapp-test-receiver",
        1024 * 1024,
        TimeSpan.FromSeconds(30));

    private static ServerAppCiAiHostOptions ProviderOptions() => new(
        ServerAppCiAiObserverProfiles.Repository,
        "refs/heads/master",
        new string('a', 40),
        "/var/lib/serverapp/admissions.jsonl",
        "/var/lib/serverapp/approvals.jsonl",
        ServerAppCiAiObserverProfiles.Development);
}
