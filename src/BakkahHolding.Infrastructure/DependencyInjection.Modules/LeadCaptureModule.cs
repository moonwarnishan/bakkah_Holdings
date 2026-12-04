using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Leads.Capture;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM1 - Capture and dedupe (ILeadService, ILeadDuplicateService, ILeadImportExportService, ILeadLegacyMigrator)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadCaptureModule
{
    public static IServiceCollection AddLeadCaptureModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // The concrete duplicate service is also resolved directly by LeadService (open / closed match helpers shared with the interface).
        services.AddScoped<LeadDuplicateService>();
        services.AddScoped<ILeadDuplicateService>(sp => sp.GetRequiredService<LeadDuplicateService>());
        services.AddScoped<ILeadService, LeadService>();
        services.AddScoped<ILeadImportExportService, LeadImportExportService>();
        services.AddScoped<ILeadLegacyMigrator, LeadLegacyMigrator>();
        services.AddScoped<LeadCaptureQueries>();
        services.AddScoped<ILeadMergeQueries>(sp => sp.GetRequiredService<LeadCaptureQueries>());
        services.AddScoped<ILeadLegacyLookup>(sp => sp.GetRequiredService<LeadCaptureQueries>());
        return services;
    }
}
