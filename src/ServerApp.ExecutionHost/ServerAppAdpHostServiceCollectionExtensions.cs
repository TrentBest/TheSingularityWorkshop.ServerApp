using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ServerApp.ExecutionHost;

/// <summary>
/// One registration entry point for the authenticated ADP host boundary. Provider/network
/// adapters and their hardened HttpClients remain explicitly host supplied.
/// </summary>
public static class ServerAppAdpHostServiceCollectionExtensions
{
    public static IServiceCollection AddServerAppAdpHost(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddServerAppOidcAuthentication(configuration);
        services.AddServerAppCiAiEvidenceHost();
        return services;
    }
}
