using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM6 - AI (IAiProvider clients, IAiProviderFactory, IAiTextService)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadAiModule
{
    public static IServiceCollection AddLeadAiModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // LM6: register services here (services.AddScoped<ILeadXxx, LeadXxx>()).
        return services;
    }
}
