using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Leads.Insights;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM5 - Scoring, conversion, reports (ILeadScoringService, ILeadConversionService, ILeadReportService)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadInsightsModule
{
    public static IServiceCollection AddLeadInsightsModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<LeadScoringService>();
        services.AddScoped<ILeadScoringService>(sp => sp.GetRequiredService<LeadScoringService>());
        services.AddScoped<ILeadScoreExplainer>(sp => sp.GetRequiredService<LeadScoringService>());
        services.AddScoped<LeadConversionService>();
        services.AddScoped<ILeadConversionService>(sp => sp.GetRequiredService<LeadConversionService>());
        services.AddScoped<ILeadConversionLookup>(sp => sp.GetRequiredService<LeadConversionService>());
        services.AddScoped<LeadReportService>();
        services.AddScoped<ILeadReportService>(sp => sp.GetRequiredService<LeadReportService>());
        services.AddScoped<ILeadReportLookupService>(sp => sp.GetRequiredService<LeadReportService>());
        return services;
    }
}
