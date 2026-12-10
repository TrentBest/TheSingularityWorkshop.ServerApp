namespace ServerApp.ExecutionHost;

/// <summary>
/// Produces bounded diagnostics safe for routine health, lifecycle, and workflow observations.
/// Exception messages and stack traces are intentionally excluded because they may contain secrets.
/// </summary>
public static class ServerRoleDiagnostic
{
    public const int MaximumStageLength = 32;
    public const int MaximumExceptionTypeLength = 64;
    public const int MaximumDescriptionLength = 128;

    public static string Describe(string stage, Exception exception)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        ArgumentNullException.ThrowIfNull(exception);

        var safeStage = Normalize(stage, MaximumStageLength);
        var failureCode = exception is ServerRoleLifecycleException lifecycleFailure
            ? Normalize(lifecycleFailure.FailureCode, MaximumStageLength)
            : safeStage;
        var safeType = Normalize(exception.GetType().Name, MaximumExceptionTypeLength);
        var hresult = unchecked((uint)exception.HResult);
        var description = $"{safeStage}/{failureCode}: {safeType} (HRESULT 0x{hresult:X8})";
        return description.Length <= MaximumDescriptionLength
            ? description
            : description[..MaximumDescriptionLength];
    }

    private static string Normalize(string value, int maximumLength)
    {
        var safe = new string(value
            .Where(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')
            .Take(maximumLength)
            .ToArray());
        return string.IsNullOrEmpty(safe) ? "unknown" : safe;
    }
}
