using Microsoft.Extensions.Configuration;
using ServerApp.CiAi;

namespace ServerApp.Host;

/// <summary>
/// Optional, fail-closed policy inputs for the ServerApp development CiAi evidence pipeline.
/// Absence disables provider staging configuration; partial configuration is an error.
/// This record does not register services, obtain credentials, or authorize task transitions.
/// </summary>
public sealed record ServerAppCiAiHostOptions(
    string Repository,
    string ApprovedProtectedRef,
    string ApprovedProtectedRevisionSha,
    string EvidenceAdmissionLedgerPath,
    string EvidenceApprovalLedgerPath,
    TheSingularityWorkshop.CiAi.CiWorkflowObserverProfile ObserverProfile)
{
    public static ServerAppCiAiHostOptions? FromConfiguration(
        IConfiguration configuration,
        ServerAppHostOptions hostOptions)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(hostOptions);

        var repository = configuration["ServerApp:CiAi:Provider:Repository"];
        var protectedRef = configuration["ServerApp:CiAi:Provider:ApprovedProtectedRef"];
        var protectedSha = configuration["ServerApp:CiAi:Provider:ApprovedProtectedRevisionSha"];
        var admissionPath = configuration["ServerApp:CiAi:EvidenceAdmissionLedgerPath"];
        var approvalPath = configuration["ServerApp:CiAi:EvidenceApprovalLedgerPath"];

        var values = new[] { repository, protectedRef, protectedSha, admissionPath, approvalPath };
        if (values.All(string.IsNullOrWhiteSpace))
            return null;
        if (values.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException(
                "CiAi provider staging configuration is partial; repository, protected workflow ref/SHA, and both evidence ledger paths must be supplied together.");

        ValidateRepository(repository!);
        if (!string.Equals(repository, ServerAppCiAiObserverProfiles.Repository, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The ServerApp development observer profile is bound only to its owning public repository.");
        ValidateProtectedRef(protectedRef!);
        if (protectedSha!.Length != 40 || !protectedSha.All(Uri.IsHexDigit))
            throw new InvalidOperationException("Approved protected workflow revision must be a full 40-character hexadecimal commit SHA.");

        var admission = ValidateAbsolutePath(admissionPath!, "evidence admission");
        var approval = ValidateAbsolutePath(approvalPath!, "evidence approval");
        var existing = new[]
        {
            hostOptions.RequestTaskMappingJournalPath,
            hostOptions.NoticeReceiptLedgerPath
        };
        var allPaths = existing.Append(admission).Append(approval).ToArray();
        if (allPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != allPaths.Length)
            throw new InvalidOperationException("CiAi mapping, notice, admission, and approval journals must use distinct paths.");

        return new ServerAppCiAiHostOptions(
            repository!,
            protectedRef!,
            protectedSha.ToLowerInvariant(),
            admission,
            approval,
            ServerAppCiAiObserverProfiles.Development);
    }

    private static void ValidateRepository(string value)
    {
        var parts = value.Split('/');
        if (parts.Length != 2 || parts.Any(part =>
            part.Length is 0 or > 100 ||
            part is "." or ".." ||
            part[0] == '.' ||
            part.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ||
            part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '-' and not '_')))
            throw new InvalidOperationException("CiAi provider repository must use canonical owner/name identity.");
    }

    private static void ValidateProtectedRef(string value)
    {
        if (!value.StartsWith("refs/heads/", StringComparison.Ordinal) || value.Length > 512 ||
            value.EndsWith('/') || value.EndsWith('.') ||
            value.Contains("..", StringComparison.Ordinal) ||
            value.Contains("//", StringComparison.Ordinal) ||
            value.Contains("@{", StringComparison.Ordinal) ||
            value.Any(character =>
                char.IsControl(character) || char.IsWhiteSpace(character) ||
                character is '~' or '^' or ':' or '?' or '*' or '[' or '\\') ||
            value.Split('/').Any(segment =>
                segment.Length == 0 ||
                segment[0] == '.' ||
                segment.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Approved protected workflow ref must satisfy Git's safe fully qualified branch-ref rules.");
    }

    private static string ValidateAbsolutePath(string value, string label)
    {
        if (!Path.IsPathFullyQualified(value))
            throw new InvalidOperationException($"CiAi {label} ledger path must be absolute.");
        return Path.GetFullPath(value);
    }
}
