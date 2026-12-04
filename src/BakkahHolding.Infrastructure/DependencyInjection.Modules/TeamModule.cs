using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M5 - Team / Board module.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class TeamModule
{
    public static IServiceCollection AddTeamModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<BakkahHolding.Application.Interfaces.ITeamService, BakkahHolding.Infrastructure.Services.Team.TeamService>();
        return services;
    }
}
