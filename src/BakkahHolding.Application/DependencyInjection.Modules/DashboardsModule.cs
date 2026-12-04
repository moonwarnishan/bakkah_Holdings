using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M2 - Dashboards: layouts, sidebar from menu catalog, dashboard home pages.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class DashboardsModule
{
    public static IServiceCollection AddDashboardsModuleApplication(this IServiceCollection services)
    {
        // M2: register services here.
        return services;
    }
}
