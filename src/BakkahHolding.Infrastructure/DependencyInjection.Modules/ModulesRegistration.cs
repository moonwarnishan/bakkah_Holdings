using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>FOUNDATION-OWNED. Calls every module's Infrastructure registration.</summary>
public static class ModulesRegistration
{
    public static IServiceCollection AddInfrastructureModules(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPublicSiteModuleInfrastructure(configuration);
        services.AddDashboardsModuleInfrastructure(configuration);
        services.AddSettingsCmsModuleInfrastructure(configuration);
        services.AddRolesPermissionsModuleInfrastructure(configuration);
        services.AddTeamModuleInfrastructure(configuration);
        services.AddServicesModuleInfrastructure(configuration);
        services.AddPaymentsModuleInfrastructure(configuration);
        services.AddBookingModuleInfrastructure(configuration);
        services.AddRentModuleInfrastructure(configuration);
        services.AddDocsSeedModuleInfrastructure(configuration);
        services.AddLeadFoundationModuleInfrastructure(configuration);
        services.AddLeadCaptureModuleInfrastructure(configuration);
        services.AddLeadPipelineModuleInfrastructure(configuration);
        services.AddLeadTasksModuleInfrastructure(configuration);
        services.AddLeadCommModuleInfrastructure(configuration);
        services.AddLeadInsightsModuleInfrastructure(configuration);
        services.AddLeadAiModuleInfrastructure(configuration);
        return services;
    }
}
