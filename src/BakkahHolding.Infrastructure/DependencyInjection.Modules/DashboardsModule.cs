using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M2 - Dashboards: layouts, sidebar from menu catalog, dashboard home pages.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class DashboardsModule
{
    public static IServiceCollection AddDashboardsModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<BakkahHolding.Application.Interfaces.IDashboardStatsService,
            BakkahHolding.Infrastructure.Services.Dashboards.DashboardStatsService>();
        return services;
    }
}
