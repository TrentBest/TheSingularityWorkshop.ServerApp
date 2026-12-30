using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ServerApp.CiAi;

/// <summary>
/// Reads workflow definitions through GitHub's Contents API at immutable commit SHAs.
/// It verifies the returned path, declared size, strict UTF-8 content, and Git blob SHA-1.
/// Redirects are rejected and only the injected read-scoped credential provider can supply
/// an Authorization token. No token is retained or logged.
/// </summary>
public sealed class GitHubApiServerAppCiAiWorkflowDefinitionReader : IServerAppCiAiWorkflowDefinitionReader
{
    public const int MaximumWorkflowBytes = 256 * 1024;
    public const int MaximumApiResponseBytes = 512 * 1024;

    private static readonly Uri ApiBase = new("https://api.github.com/");
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HttpClient _httpClient;
    private readonly IServerAppCiAiGitHubCredentialProvider _credentials;

    public GitHubApiServerAppCiAiWorkflowDefinitionReader(
        HttpClient httpClient,
        IServerAppCiAiGitHubCredentialProvider credentials)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
    }

    public async Task<ServerAppCiAiWorkflowDefinitionBytes> ReadAsync(
        string repository,
        string workflowPath,
        string runWorkflowRef,
        string runWorkflowSha,
        string approvedProtectedRef,
        string approvedProtectedRevisionSha,
        CancellationToken cancellationToken = default)
    {
        ValidateRepository(repository);
        ValidateWorkflowPath(workflowPath);
        ValidateRef(runWorkflowRef, nameof(runWorkflowRef));
        ValidateSha(runWorkflowSha, nameof(runWorkflowSha));
        ValidateRef(approvedProtectedRef, nameof(approvedProtectedRef));
        ValidateSha(approvedProtectedRevisionSha, nameof(approvedProtectedRevisionSha));

        var runBytes = await ReadAtCommitAsync(
            repository, workflowPath, runWorkflowSha, cancellationToken).ConfigureAwait(false);
        var approvedBytes = await ReadAtCommitAsync(
            repository, workflowPath, approvedProtectedRevisionSha, cancellationToken).ConfigureAwait(false);

        return new ServerAppCiAiWorkflowDefinitionBytes(
            repository,
            workflowPath,
            runWorkflowRef,
            runWorkflowSha,
            approvedProtectedRef,
            approvedProtectedRevisionSha,
            runBytes,
            approvedBytes);
    }

    private async Task<byte[]> ReadAtCommitAsync(
        string repository,
        string workflowPath,
        string commitSha,
        CancellationToken cancellationToken)
    {
        var token = await _credentials.GetReadTokenAsync(repository, cancellationToken).ConfigureAwait(false);
        if (token is { Length: > 0 } &&
            (token.Length > 4096 || token.Any(character => char.IsControl(character) || char.IsWhiteSpace(character))))
            throw new UnauthorizedAccessException("GitHub credential provider returned an invalid read token.");

        var uri = BuildContentsUri(repository, workflowPath, commitSha);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.UserAgent.ParseAdd("TheSingularityWorkshop.ServerApp/1.0");
        if (!string.IsNullOrEmpty(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        if (response.RequestMessage?.RequestUri is not Uri finalUri ||
            !string.Equals(finalUri.AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("GitHub workflow-content response redirected away from the exact API request.");

        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"GitHub workflow-content read failed with HTTP {(int)response.StatusCode}.",
                null,
                response.StatusCode);

        var body = await ReadBoundedResponseAsync(response, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !TryGetString(root, "type", out var type) || type != "file" ||
            !TryGetString(root, "path", out var returnedPath) ||
            !string.Equals(returnedPath, workflowPath, StringComparison.Ordinal) ||
            !TryGetString(root, "sha", out var blobSha) || !IsSha(blobSha) ||
            !TryGetString(root, "encoding", out var encoding) || encoding != "base64" ||
            !root.TryGetProperty("size", out var sizeElement) ||
            !sizeElement.TryGetInt32(out var declaredSize) ||
            declaredSize is <= 0 or > MaximumWorkflowBytes ||
            !TryGetString(root, "content", out var encodedContent))
            throw new InvalidDataException("GitHub Contents API did not return the exact bounded workflow file contract.");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(encodedContent);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("GitHub workflow content was not valid base64.", exception);
        }

        if (bytes.Length != declaredSize)
            throw new InvalidDataException("GitHub workflow content length did not match its declared size.");

        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("GitHub workflow content was not valid UTF-8.", exception);
        }

        if (text.Contains('\0'))
            throw new InvalidDataException("GitHub workflow content contained a NUL character.");

        var actualBlobSha = ComputeGitBlobSha1(bytes);
        if (!FixedTimeShaEquals(blobSha, actualBlobSha))
            throw new InvalidDataException("GitHub workflow content did not match the returned Git blob SHA.");

        return bytes;
    }

    private static Uri BuildContentsUri(string repository, string workflowPath, string commitSha)
    {
        var repositoryParts = repository.Split('/');
        var escapedPath = string.Join("/", workflowPath.Split('/').Select(Uri.EscapeDataString));
        var relative = "repos/" + Uri.EscapeDataString(repositoryParts[0]) + "/" +
            Uri.EscapeDataString(repositoryParts[1]) + "/contents/" + escapedPath +
            "?ref=" + Uri.EscapeDataString(commitSha);
        return new Uri(ApiBase, relative);
    }

    private static async Task<byte[]> ReadBoundedResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is long length && length > MaximumApiResponseBytes)
            throw new InvalidDataException("GitHub workflow-content API response exceeded the bounded response size.");

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > MaximumApiResponseBytes)
                throw new InvalidDataException("GitHub workflow-content API response exceeded the bounded response size.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static string ComputeGitBlobSha1(ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes("blob " + content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0"));
        hash.AppendData(content);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static bool FixedTimeShaEquals(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(left), Convert.FromHexString(right));

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;
        value = property.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static void ValidateRepository(string repository)
    {
        var parts = repository?.Split('/') ?? Array.Empty<string>();
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Length > 100 ||
            part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '-' and not '_')))
            throw new ArgumentException("Repository must use canonical owner/name identity.", nameof(repository));
    }

    private static void ValidateWorkflowPath(string workflowPath)
    {
        if (string.IsNullOrWhiteSpace(workflowPath) ||
            !workflowPath.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            !(workflowPath.EndsWith(".yml", StringComparison.Ordinal) ||
              workflowPath.EndsWith(".yaml", StringComparison.Ordinal)) ||
            workflowPath.Length > 512 || workflowPath.Contains('\\') ||
            workflowPath.Contains(':') || workflowPath.Contains('?') || workflowPath.Contains('#') ||
            workflowPath.Split('/').Any(part => part.Length == 0 || part is "." or ".." ||
                part.Any(char.IsControl)))
            throw new ArgumentException("Workflow path must be a safe bounded path under .github/workflows.", nameof(workflowPath));
    }

    private static void ValidateRef(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 ||
            !value.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            value.Contains('\\') || value.Contains("..", StringComparison.Ordinal) ||
            value.Contains("//", StringComparison.Ordinal) ||
            value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)))
            throw new ArgumentException("Workflow ref must be a safe fully qualified branch ref.", parameterName);
    }

    private static void ValidateSha(string value, string parameterName)
    {
        if (!IsSha(value))
            throw new ArgumentException("Workflow revision must be a full 40-character hexadecimal commit SHA.", parameterName);
    }

    private static bool IsSha(string? value) =>
        value is { Length: 40 } && value.All(Uri.IsHexDigit);
}
