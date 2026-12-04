using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// LM3 - Tasks, SLA and jobs (ILeadTaskService, ILeadSlaService, ILeadNotificationService, background services)
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureModules(); only edit the body of this method.
/// </summary>
public static class LeadTasksModule
{
    public static IServiceCollection AddLeadTasksModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<BakkahHolding.Application.Interfaces.ILeadTaskService, BakkahHolding.Infrastructure.Services.Leads.LeadTaskService>();
        services.AddScoped<BakkahHolding.Application.Interfaces.ILeadSlaService, BakkahHolding.Infrastructure.Services.Leads.LeadSlaService>();
        services.AddScoped<BakkahHolding.Application.Interfaces.ILeadNotificationService, BakkahHolding.Infrastructure.Services.Leads.LeadNotificationService>();
        return services;
    }
}
