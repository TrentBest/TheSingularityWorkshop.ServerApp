using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace ServerApp.CiAi;

/// <summary>
/// Reads a workflow definition through GitHub's read-only Contents API at an immutable commit
/// SHA. The returned Git blob SHA is independently recomputed from the exact decoded bytes.
/// </summary>
public sealed class GitHubApiCiAiWorkflowDefinitionReader : IServerAppCiAiWorkflowDefinitionReader
{
    private const int MaximumWorkflowBytes = 1024 * 1024;
    private const int MaximumResponseBytes = 2 *  1024 * 1024;
    private static readonly Uri ApiBaseUri = new("https://api.github.com/");
    private readonly HttpClient _httpClient;
    private readonly IServerAppCiAiGitHubCredentialProvider _credentials;

    public GitHubApiCiAiWorkflowDefinitionReader(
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

        var runBytes = await ReadAtRevisionAsync(
            repository, workflowPath, runWorkflowSha, cancellationToken).ConfigureAwait(false);
        var approvedBytes = string.Equals(runWorkflowSha, approvedProtectedRevisionSha, StringComparison.OrdinalIgnoreCase)
            ? runBytes
            : await ReadAtRevisionAsync(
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

    private async Task<ReadOnlyMemory<byte>> ReadAtRevisionAsync(
        string repository,
        string workflowPath,
        string revisionSha,
        CancellationToken cancellationToken)
    {
        var token = await _credentials.GetReadTokenAsync(repository, cancellationToken).ConfigureAwait(false);
        if (token is not null && (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace)))
            throw new InvalidOperationException("GitHub credential provider returned an invalid read token.");

        var encodedPath = string.Join("/", workflowPath.Split('/').Select(Uri.EscapeDataString));
        var requestUri = new Uri(ApiBaseUri,
            $"repos/{repository}/contents/{encodedPath}?ref={Uri.EscapeDataString(revisionSha)}");

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("TheSingularityWorkshop-ServerApp/1.0");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);

        // The Contents API is expected to return JSON directly. Refuse redirects so a credential
        // or response cannot silently cross an origin or change the requested resource.
        if (response.RequestMessage?.RequestUri != requestUri || response.StatusCode is >= System.Net.HttpStatusCode.MultipleChoices and < System.Net.HttpStatusCode.BadRequest)
            throw new InvalidDataException("GitHub workflow content retrieval redirected away from the exact API request.");
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            throw new InvalidDataException("GitHub workflow content response exceeds the configured bound.");

        var responseBytes = await ReadBoundedAsync(
            response.Content, MaximumResponseBytes, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(responseBytes, new JsonDocumentOptions { MaxDepth = 16 });
        var root = document.RootElement;
        if (!string.Equals(root.GetProperty("type").GetString(), "file", StringComparison.Ordinal) ||
            !string.Equals(root.GetProperty("path").GetString(), workflowPath, StringComparison.Ordinal) ||
            !string.Equals(root.GetProperty("encoding").GetString(), "base64", StringComparison.Ordinal))
            throw new InvalidDataException("GitHub returned a different path, non-file object, or unsupported content encoding.");

        var blobSha = root.GetProperty("sha").GetString();
        var htmlUrl = root.GetProperty("html_url").GetString();
        var expectedHtmlPath = $"/{repository}/blob/{revisionSha}/{workflowPath}";
        if (!IsSha(blobSha) || !Uri.TryCreate(htmlUrl, UriKind.Absolute, out var browserUri) ||
            !string.Equals(browserUri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) ||
            !string.Equals(browserUri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            browserUri.Query.Length != 0 || browserUri.Fragment.Length != 0 ||
            !string.Equals(Uri.UnescapeDataString(browserUri.AbsolutePath), expectedHtmlPath, StringComparison.Ordinal))
            throw new InvalidDataException("GitHub response is not bound to the requested repository, workflow path, and immutable revision.");

        var encodedContent = root.GetProperty("content").GetString()
            ?? throw new InvalidDataException("GitHub workflow response omitted file content.");
        byte[] content;
        try
        {
            content = Convert.FromBase64String(encodedContent);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("GitHub workflow content was not valid base64.", exception);
        }

        if (content.Length is 0 or > MaximumWorkflowBytes)
            throw new InvalidDataException("Workflow content is empty or exceeds the configured one-megabyte limit.");

        var gitHeader = System.Text.Encoding.UTF8.GetBytes($"blob {content.Length}\0");
        var gitObject = new byte[gitHeader.Length + content.Length];
        Buffer.BlockCopy(gitHeader, 0, gitObject, 0, gitHeader.Length);
        Buffer.BlockCopy(content, 0, gitObject, gitHeader.Length, content.Length);
        var computedBlobSha = Convert.ToHexString(SHA1.HashData(gitObject)).ToLowerInvariant();
        if (!string.Equals(computedBlobSha, blobSha, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Decoded workflow bytes do not match GitHub's declared Git blob SHA.");

        return content;
    }

    private static async Task<byte[]> ReadBoundedAsync(
        HttpContent content, int maximumBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            if (output.Length + read > maximumBytes)
                throw new InvalidDataException("GitHub API response exceeded the configured byte limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static void ValidateRepository(string repository)
    {
        var parts = repository?.Split('/') ?? Array.Empty<string>();
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
            part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_')))
            throw new ArgumentException("Repository must use canonical owner/name identity.", nameof(repository));
    }

    private static void ValidateWorkflowPath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(".github/workflows/", StringComparison.Ordinal) ||
            !(value.EndsWith(".yml", StringComparison.Ordinal) || value.EndsWith(".yaml", StringComparison.Ordinal)) ||
            value.Contains('\\') || value.Contains(':') || value.Contains('?') || value.Contains('#') ||
            value.Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            throw new ArgumentException("Workflow path must be a safe path under .github/workflows.", nameof(value));
    }

    private static void ValidateRef(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 ||
            !value.StartsWith("refs/", StringComparison.Ordinal) ||
            value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character)) ||
            value.Contains('\\') || value.Contains("..", StringComparison.Ordinal) || value.Contains("//", StringComparison.Ordinal))
            throw new ArgumentException("A safe fully qualified Git ref is required.", name);
    }

    private static void ValidateSha(string value, string name)
    {
        if (!IsSha(value))
            throw new ArgumentException("A full 40-character hexadecimal Git commit SHA is required.", name);
    }

    private static bool IsSha(string? value) =>
        value is { Length: 40 } && value.All(Uri.IsHexDigit);
}
