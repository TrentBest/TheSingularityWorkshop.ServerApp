using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ServerApp.CiAi;

public static class GitHubApiServerAppCiAiWorkflowDefinitionReaderContractChecks
{
    public static async Task ReadsExactImmutableWorkflowDefinitionsAndVerifiesBlobSha()
    {
        const string workflowPath = ".github/workflows/ci.yml";
        var bytes = Encoding.UTF8.GetBytes("name: Contract CI\non:\n  workflow_dispatch:\njobs:\n  verify:\n    runs-on: ubuntu-latest\n");
        var blobSha = GitBlobSha(bytes);
        using var handler = new FakeGitHubContentsHandler(workflowPath, bytes, blobSha);
        using var client = new HttpClient(handler);
        var credentials = new FakeCredentialProvider("ghs_read_only_test_token");
        var reader = new GitHubApiServerAppCiAiWorkflowDefinitionReader(client, credentials);
        var commitSha = new string('a', 40);

        var result = await reader.ReadAsync(
            "TrentBest/ServerApp",
            workflowPath,
            "refs/heads/development",
            commitSha,
            "refs/heads/development",
            commitSha);

        if (credentials.Calls != 2 || credentials.Repositories.Any(value => value != "TrentBest/ServerApp") ||
            handler.Requests.Count != 2 ||
            handler.Requests.Any(request =>
                request.Uri.Scheme != Uri.UriSchemeHttps ||
                request.Uri.Host != "api.github.com" ||
                !request.Uri.AbsolutePath.EndsWith("/contents/.github/workflows/ci.yml", StringComparison.Ordinal) ||
                request.Uri.Query != "?ref=" + commitSha ||
                request.AuthorizationScheme != "Bearer" ||
                request.AuthorizationParameter != "ghs_read_only_test_token" ||
                !request.Accept.Contains("application/vnd.github+json", StringComparison.OrdinalIgnoreCase) ||
                request.ApiVersion != "2022-11-28" ||
                string.IsNullOrWhiteSpace(request.UserAgent)) ||
            !result.AtRunRevision.Span.SequenceEqual(bytes) ||
            !result.AtApprovedRevision.Span.SequenceEqual(bytes) ||
            result.Repository != "TrentBest/ServerApp" ||
            result.WorkflowPath != workflowPath ||
            result.RunWorkflowSha != commitSha ||
            result.ApprovedProtectedRevisionSha != commitSha)
            throw new InvalidOperationException("GitHub workflow reader did not fetch and verify both exact immutable workflow revisions.");
    }

    public static async Task RejectsWrongGitBlobShaAndRedirects()
    {
        const string workflowPath = ".github/workflows/ci.yml";
        var bytes = Encoding.UTF8.GetBytes("name: CI\n");
        var commitSha = new string('b', 40);

        using (var wrongHashHandler = new FakeGitHubContentsHandler(
            workflowPath, bytes, new string('f', 40)))
        using (var wrongHashClient = new HttpClient(wrongHashHandler))
        {
            var credentials = new FakeCredentialProvider("ghs_read_only_test_token");
            var reader = new GitHubApiServerAppCiAiWorkflowDefinitionReader(wrongHashClient, credentials);
            var rejected = false;
            try
            {
                await reader.ReadAsync(
                    "TrentBest/ServerApp", workflowPath,
                    "refs/heads/development", commitSha,
                    "refs/heads/development", commitSha);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            if (!rejected || wrongHashHandler.Requests.Count != 1)
                throw new InvalidOperationException("Workflow bytes with a mismatched Git blob SHA were accepted.");
        }

        using (var redirectHandler = new FakeGitHubContentsHandler(
            workflowPath, bytes, GitBlobSha(bytes),
            redirectUri: new Uri("https://attacker.example/redirected")))
        using (var redirectClient = new HttpClient(redirectHandler))
        {
            var reader = new GitHubApiServerAppCiAiWorkflowDefinitionReader(
                redirectClient, new FakeCredentialProvider("ghs_read_only_test_token"));
            var rejected = false;
            try
            {
                await reader.ReadAsync(
                    "TrentBest/ServerApp", workflowPath,
                    "refs/heads/development", commitSha,
                    "refs/heads/development", commitSha);
            }
            catch (UnauthorizedAccessException)
            {
                rejected = true;
            }
            if (!rejected)
                throw new InvalidOperationException("Redirected GitHub workflow content was accepted.");
        }
    }

    public static async Task RejectsUnsafePathAndOversizedWorkflowBeforeAdmission()
    {
        var commitSha = new string('c', 40);
        using (var handler = new FakeGitHubContentsHandler(
            ".github/workflows/ci.yml", Encoding.UTF8.GetBytes("name: CI\n"), reportedSize: GitHubApiServerAppCiAiWorkflowDefinitionReader.MaximumWorkflowBytes + 1))
        using (var client = new HttpClient(handler))
        {
            var credentials = new FakeCredentialProvider(null);
            var reader = new GitHubApiServerAppCiAiWorkflowDefinitionReader(client, credentials);
            var unsafePathRejected = false;
            try
            {
                await reader.ReadAsync(
                    "TrentBest/ServerApp", ".github/workflows/../attacker.yml",
                    "refs/heads/development", commitSha,
                    "refs/heads/development", commitSha);
            }
            catch (ArgumentException)
            {
                unsafePathRejected = true;
            }
            if (!unsafePathRejected || credentials.Calls != 0 || handler.Requests.Count != 0)
                throw new InvalidOperationException("Unsafe workflow path reached the credential or HTTP boundary.");

            var oversizedRejected = false;
            try
            {
                await reader.ReadAsync(
                    "TrentBest/ServerApp", ".github/workflows/ci.yml",
                    "refs/heads/development", commitSha,
                    "refs/heads/development", commitSha);
            }
            catch (InvalidDataException)
            {
                oversizedRejected = true;
            }
            if (!oversizedRejected || handler.Requests.Count != 1)
                throw new InvalidOperationException("Oversized workflow definition was admitted.");
        }
    }

    private static string GitBlobSha(ReadOnlySpan<byte> bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes("blob " + bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0"));
        hash.AppendData(bytes);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private sealed class FakeCredentialProvider : IServerAppCiAiGitHubCredentialProvider
    {
        public FakeCredentialProvider(string? token) => Token = token;
        public string? Token { get; }
        public int Calls { get; private set; }
        public List<string> Repositories { get; } = [];

        public ValueTask<string?> GetReadTokenAsync(string repository, CancellationToken cancellationToken)
        {
            Calls++;
            Repositories.Add(repository);
            return ValueTask.FromResult(Token);
        }
    }

    private sealed record RequestSnapshot(
        Uri Uri,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string Accept,
        string? ApiVersion,
        string? UserAgent);

    private sealed class FakeGitHubContentsHandler : HttpMessageHandler
    {
        private readonly string _path;
        private readonly byte[] _bytes;
        private readonly string _blobSha;
        private readonly int? _reportedSize;
        private readonly Uri? _redirectUri;

        public FakeGitHubContentsHandler(
            string path,
            byte[] bytes,
            string? reportedSha = null,
            int? reportedSize = null,
            string? reportedPath = null,
            Uri? redirectUri = null)
        {
            _path = reportedPath ?? path;
            _bytes = bytes;
            _blobSha = reportedSha ?? GitBlobSha(bytes);
            _reportedSize = reportedSize;
            _redirectUri = redirectUri;
        }

        public List<RequestSnapshot> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri
                ?? throw new InvalidOperationException("Test HTTP request had no URI.");
            Requests.Add(new RequestSnapshot(
                uri,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                string.Join(",", request.Headers.Accept.Select(value => value.MediaType)),
                request.Headers.TryGetValues("X-GitHub-Api-Version", out var versions) ? versions.SingleOrDefault() : null,
                string.Join(" ", request.Headers.UserAgent.Select(value => value.ToString()))));

            var json = JsonSerializer.Serialize(new
            {
                type = "file",
                path = _path,
                sha = _blobSha,
                size = _reportedSize ?? _bytes.Length,
                encoding = "base64",
                content = Convert.ToBase64String(_bytes)
            });
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            // HttpClient responses carry the request that produced them. Model that
            // explicitly so the reader can distinguish an ordinary response from a redirect.
            response.RequestMessage = new HttpRequestMessage(
                HttpMethod.Get, _redirectUri ?? uri);
            return Task.FromResult(response);
        }
    }
}
