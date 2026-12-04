using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM4 - Communication and assignment (ILeadVisibility, ILeadAssignmentService, ILeadCommunicationService)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadCommModule
{
    public static IServiceCollection AddLeadCommModuleApplication(this IServiceCollection services)
    {
        // LM4: register services here.
        return services;
    }
}
