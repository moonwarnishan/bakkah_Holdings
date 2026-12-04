using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M1 - Public site: layout, home, public pages, auth pages, menu rendering.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class PublicSiteWebModule
{
    public static IServiceCollection AddPublicSiteModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // M1: register services here.
        return services;
    }
}
