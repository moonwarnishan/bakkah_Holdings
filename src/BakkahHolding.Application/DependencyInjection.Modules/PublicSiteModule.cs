using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M1 - Public site: layout, home, public pages, auth pages, menu rendering.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class PublicSiteModule
{
    public static IServiceCollection AddPublicSiteModuleApplication(this IServiceCollection services)
    {
        // M1: register services here.
        return services;
    }
}
