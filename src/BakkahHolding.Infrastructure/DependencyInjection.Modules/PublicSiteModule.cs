using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M1 - Public site: layout, home, public pages, auth pages, menu rendering.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class PublicSiteModule
{
    public static IServiceCollection AddPublicSiteModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // M1: register services here.
        return services;
    }
}
