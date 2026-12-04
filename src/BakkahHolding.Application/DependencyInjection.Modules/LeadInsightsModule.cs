using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM5 - Scoring, conversion, reports (ILeadScoringService, ILeadConversionService, ILeadReportService)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadInsightsModule
{
    public static IServiceCollection AddLeadInsightsModuleApplication(this IServiceCollection services)
    {
        // LM5: register services here.
        return services;
    }
}
