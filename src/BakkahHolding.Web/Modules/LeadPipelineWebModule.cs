using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Infrastructure.Services.Leads.Pipeline;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM2 - Pipeline UI (ILeadLookupService, ILeadPipelineService)
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from AddWebModules(); only edit the body of this method.
/// </summary>
public static class LeadPipelineWebModule
{
    public static IServiceCollection AddLeadPipelineModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // Private lead document storage OUTSIDE wwwroot (App_Data/lead-documents), served only through scope-checked actions.
        services.AddSingleton(sp => new LeadDocumentStorage(
            Path.Combine(sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "App_Data", "lead-documents")));
        services.AddScoped<BakkahHolding.Web.Services.Leads.Pipeline.LeadPartialRenderer>();
        services.AddScoped<BakkahHolding.Web.Services.Leads.Pipeline.LeadFilterOptionsBuilder>();
        return services;
    }
}
