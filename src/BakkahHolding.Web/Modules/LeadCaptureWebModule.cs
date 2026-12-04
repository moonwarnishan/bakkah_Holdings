using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Web.Services.Jobs;
using BakkahHolding.Web.Services.Leads.Capture;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM1 - Capture and dedupe (ILeadService, ILeadDuplicateService, ILeadImportExportService, ILeadLegacyMigrator)
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from AddWebModules(); only edit the body of this method.
/// </summary>
public static class LeadCaptureWebModule
{
    public static IServiceCollection AddLeadCaptureModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBackgroundJobInfrastructure();
        services.AddScoped<ILeadCaptureService, LeadCaptureService>();
        services.AddHostedService<LeadLegacyMigrationHostedService>();
        return services;
    }
}
