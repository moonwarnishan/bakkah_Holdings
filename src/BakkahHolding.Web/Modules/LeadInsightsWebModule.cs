using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM5 - Scoring, conversion, reports (ILeadScoringService, ILeadConversionService, ILeadReportService)
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from AddWebModules(); only edit the body of this method.
/// </summary>
public static class LeadInsightsWebModule
{
    public static IServiceCollection AddLeadInsightsModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // LM5: register services here.
        return services;
    }
}
