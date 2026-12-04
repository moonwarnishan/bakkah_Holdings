using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M2 - Dashboards: layouts, sidebar from menu catalog, dashboard home pages.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class DashboardsWebModule
{
    public static IServiceCollection AddDashboardsModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // M2: register services here.
        return services;
    }
}
