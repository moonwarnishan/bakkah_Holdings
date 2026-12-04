using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Web.Services.Jobs;
using BakkahHolding.Web.Services.LeadJobs;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// LM3 - Tasks, SLA and jobs (ILeadTaskService, ILeadSlaService, ILeadNotificationService, background services)
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from AddWebModules(); only edit the body of this method.
/// </summary>
public static class LeadTasksWebModule
{
    public static IServiceCollection AddLeadTasksModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        BackgroundJobServiceCollectionExtensions.AddBackgroundJobInfrastructure(services);
        services.AddHostedService<LeadTaskReminderService>();
        services.AddHostedService<LeadSlaMonitorService>();
        return services;
    }
}
