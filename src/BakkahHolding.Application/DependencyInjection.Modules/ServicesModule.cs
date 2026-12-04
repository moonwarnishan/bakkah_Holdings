using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M6 - Services marketplace: catalog, requests, providers.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class ServicesModule
{
    public static IServiceCollection AddServicesModuleApplication(this IServiceCollection services)
    {
        // M6: register services here.
        return services;
    }
}
