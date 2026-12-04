using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M4 - Roles and permissions UI, user role assignment, attribute migration.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class RolesPermissionsModule
{
    public static IServiceCollection AddRolesPermissionsModuleApplication(this IServiceCollection services)
    {
        // M4: register services here.
        return services;
    }
}
