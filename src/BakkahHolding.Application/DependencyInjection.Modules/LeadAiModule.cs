using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM6 - AI (IAiProvider clients, IAiProviderFactory, IAiTextService)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadAiModule
{
    public static IServiceCollection AddLeadAiModuleApplication(this IServiceCollection services)
    {
        // LM6: register services here.
        return services;
    }
}
