using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Leads;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>FOUNDATION-OWNED. Lead foundation services that every lead module depends on. Module agents never edit this file.</summary>
public static class LeadFoundationModule
{
    public static IServiceCollection AddLeadFoundationModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddScoped<ILeadSettingsService, LeadSettingsService>();
        services.AddScoped<IAiSettingsService, AiSettingsService>();
        services.AddScoped<ILeadActivityService, LeadActivityService>();
        return services;
    }
}
