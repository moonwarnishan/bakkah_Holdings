using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M5 - Team / Board module.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class TeamWebModule
{
    public static IServiceCollection AddTeamModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // M5: register services here.
        return services;
    }
}
