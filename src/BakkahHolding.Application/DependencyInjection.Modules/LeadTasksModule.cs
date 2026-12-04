using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// LM3 - Tasks, SLA and jobs (ILeadTaskService, ILeadSlaService, ILeadNotificationService, background services)
/// Register this module's Application-layer services here (interfaces: Application/Interfaces/Leads/*.cs).
/// Already called from AddApplicationModules(); only edit the body of this method.
/// </summary>
public static class LeadTasksModule
{
    public static IServiceCollection AddLeadTasksModuleApplication(this IServiceCollection services)
    {
        // LM3: register services here.
        return services;
    }
}
