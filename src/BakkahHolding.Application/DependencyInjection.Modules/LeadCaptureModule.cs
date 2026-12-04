using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM1 - Capture and dedupe (ILeadService, ILeadDuplicateService, ILeadImportExportService, ILeadLegacyMigrator)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadCaptureModule
{
    public static IServiceCollection AddLeadCaptureModuleApplication(this IServiceCollection services)
    {
        // LM1: register services here.
        return services;
    }
}
