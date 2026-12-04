using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM2 - Pipeline UI (ILeadLookupService, ILeadPipelineService)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadPipelineModule
{
    public static IServiceCollection AddLeadPipelineModuleApplication(this IServiceCollection services)
    {
        // LM2: register services here.
        return services;
    }
}
