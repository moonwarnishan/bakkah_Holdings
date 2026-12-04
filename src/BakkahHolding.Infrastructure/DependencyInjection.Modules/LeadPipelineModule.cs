using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Leads.Pipeline;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM2 - Pipeline UI (ILeadLookupService, ILeadPipelineService)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadPipelineModule
{
    public static IServiceCollection AddLeadPipelineModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ILeadLookupService, LeadLookupService>();
        services.AddScoped<LeadPipelineService>();
        services.AddScoped<ILeadPipelineService>(sp => sp.GetRequiredService<LeadPipelineService>());
        // LeadDocumentStorage (singleton, needs the content root) is registered by LeadPipelineWebModule.
        services.AddScoped<LeadDocumentService>();
        return services;
    }
}
