using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M5 - Team / Board module.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class TeamModule
{
    public static IServiceCollection AddTeamModuleApplication(this IServiceCollection services)
    {
        // M5: register services here.
        return services;
    }
}
