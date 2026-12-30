using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace ServerApp.Host;

/// <summary>
/// Optional durable task/repair/packet stores required before the human approval coordinator
/// can be composed with the pinned FSM_Execution acceptance service. Absence keeps apply disabled.
/// </summary>
public sealed record ServerAppCiAiExecutionHostOptions(
    string TaskStorePath,
    string RepairAttemptJournalPath,
    string PacketReceiptStorePath,
    TimeSpan MaximumDuration)
{
    public static ServerAppCiAiExecutionHostOptions? FromConfiguration(
        IConfiguration configuration,
        ServerAppHostOptions hostOptions,
        ServerAppCiAiHostOptions? providerOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(hostOptions);

        var taskPath = configuration["ServerApp:CiAi:Execution:TaskStorePath"];
        var repairPath = configuration["ServerApp:CiAi:Execution:RepairAttemptJournalPath"];
        var receiptPath = configuration["ServerApp:CiAi:Execution:PacketReceiptStorePath"];
        var durationText = configuration["ServerApp:CiAi:Execution:MaximumDurationSeconds"];
        var values = new[] { taskPath, repairPath, receiptPath, durationText };
        if (values.All(string.IsNullOrWhiteSpace))
            return null;
        if (values.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException(
                "CiAi Execution apply configuration is partial; task store, repair journal, packet receipt store, and maximum duration must be supplied together.");
        if (providerOptions is null)
            throw new InvalidOperationException(
                "CiAi Execution apply cannot be configured until the provider staging policy is complete.");

        if (!int.TryParse(durationText, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds is < 1 or > 86400)
            throw new InvalidOperationException("CiAi Execution maximum duration must be an integer from 1 to 86400 seconds.");

        var task = ValidateAbsolutePath(taskPath!, "task store");
        var repair = ValidateAbsolutePath(repairPath!, "repair-attempt journal");
        var receipt = ValidateAbsolutePath(receiptPath!, "packet receipt store");
        var allPaths = new[]
        {
            hostOptions.RequestTaskMappingJournalPath,
            hostOptions.NoticeReceiptLedgerPath,
            providerOptions.EvidenceAdmissionLedgerPath,
            providerOptions.EvidenceApprovalLedgerPath,
            task,
            repair,
            receipt
        };
        if (allPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != allPaths.Length)
            throw new InvalidOperationException(
                "CiAi mapping, notice, evidence, task, repair, and packet receipt journals must use distinct paths.");

        return new ServerAppCiAiExecutionHostOptions(
            task, repair, receipt, TimeSpan.FromSeconds(seconds));
    }

    private static string ValidateAbsolutePath(string value, string label)
    {
        if (!Path.IsPathFullyQualified(value))
            throw new InvalidOperationException($"CiAi {label} path must be absolute.");
        return Path.GetFullPath(value);
    }
}
