using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M6 - Services marketplace: catalog, requests, providers.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class ServicesWebModule
{
    public static IServiceCollection AddServicesModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // M6: register services here.
        return services;
    }
}
