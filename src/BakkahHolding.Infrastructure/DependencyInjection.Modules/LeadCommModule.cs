using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Infrastructure.Services.Leads;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM4 - Communication and assignment (ILeadVisibility, ILeadAssignmentService, ILeadCommunicationService)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadCommModule
{
    public static IServiceCollection AddLeadCommModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddScoped<ILeadVisibility, LeadVisibility>();
        services.AddScoped<ILeadAssignmentService, LeadAssignmentService>();
        services.AddScoped<ILeadCommunicationService, LeadCommunicationService>();
        services.AddScoped<ILeadCommLookupService, LeadCommLookupService>();
        return services;
    }
}
