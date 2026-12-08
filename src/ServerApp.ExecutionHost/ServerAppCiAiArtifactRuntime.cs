using Microsoft.AspNetCore.Routing;
using TheSingularityWorkshop.Execution;
using TheSingularityWorkshop.Execution.Approvals;

namespace ServerApp.ExecutionHost;

/// <summary>
/// Concrete ServerApp composition for the CiAi artifact blob path. It reuses Execution's
/// immutable content-addressed file store and pinned HTTPS transport while leaving identity,
/// token issuance, listener lifetime, and public-origin configuration host supplied.
/// </summary>
/// <remarks>
/// The caller must register <see cref="Storage"/> and the request-scoped authentication
/// collaborators in its ASP.NET Core service container, map the storage endpoints, and
/// configure the HTTPS listener for <see cref="PublicOrigin"/>. This class does not start
/// a listener or manufacture credentials.
/// </remarks>
public sealed class ServerAppCiAiArtifactRuntime : IDisposable
{
    private readonly PinnedHttpsCiAiArtifactTransport _transport;
    private bool _disposed;

    public ServerAppCiAiArtifactRuntime(
        string artifactStoreDirectory,
        Uri publicOrigin,
        JsonlCiAiRequestTaskMappingJournal mappings,
        ICiAiArtifactStorageAuthenticator storageAuthenticator,
        ICiAiArtifactRetrievalCredentialProvider retrievalCredentials,
        string receiverIdentity,
        TimeSpan? retrievalTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactStoreDirectory);
        ArgumentNullException.ThrowIfNull(publicOrigin);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(storageAuthenticator);
        ArgumentNullException.ThrowIfNull(retrievalCredentials);
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverIdentity);
        if (!publicOrigin.IsAbsoluteUri ||
            !string.Equals(publicOrigin.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            publicOrigin.Port != 443 || publicOrigin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(publicOrigin.UserInfo) ||
            !string.IsNullOrEmpty(publicOrigin.Query) ||
            !string.IsNullOrEmpty(publicOrigin.Fragment))
            throw new ArgumentException("CiAi artifact public origin must be a credential-free HTTPS origin on port 443.", nameof(publicOrigin));

        PublicOrigin = publicOrigin;
        var store = new FileSystemQuarantinedSupportingArtifactStore(artifactStoreDirectory);
        Storage = new CiAiArtifactStorageCoordinator(
            mappings, store, storageAuthenticator, PublicOrigin, receiverIdentity);
        _transport = PinnedHttpsCiAiArtifactTransport.Create(
            [publicOrigin], retrievalTimeout, retrievalCredentials);
    }

    public Uri PublicOrigin { get; }
    public CiAiArtifactStorageCoordinator Storage { get; }
    public ICiAiArtifactTransport Transport => _transport;

    /// <summary>
    /// Maps the bounded upload and request-bound retrieval endpoints. The host must separately
    /// map the authenticated artifact-ready notice endpoint and the human-approval API.
    /// </summary>
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapCiAiArtifactStorage();
    }

    /// <summary>
    /// Maps both artifact blob endpoints and the authenticated workflow-evidence lifecycle
    /// ingress. The caller supplies the already-composed durable task/evidence host instances.
    /// </summary>
    public void MapEndpoints(
        IEndpointRouteBuilder endpoints,
        ServerAppCiAiEvidenceHost evidenceHost,
        ServerAppAutonomousDevelopmentHost autonomousDevelopmentHost,
        TimeSpan maximumRepairDuration)
    {
        MapEndpoints(endpoints);
        endpoints.MapServerAppCiAiEvidenceIngress(
            evidenceHost, autonomousDevelopmentHost, maximumRepairDuration);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _transport.Dispose();
    }
}
