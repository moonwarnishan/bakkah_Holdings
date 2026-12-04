using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>FOUNDATION-OWNED. Calls every module's Web registration. Module agents never edit this file.</summary>
public static class ModulesRegistration
{
    public static IServiceCollection AddWebModules(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPublicSiteModuleWeb(configuration);
        services.AddDashboardsModuleWeb(configuration);
        services.AddSettingsCmsModuleWeb(configuration);
        services.AddRolesPermissionsModuleWeb(configuration);
        services.AddTeamModuleWeb(configuration);
        services.AddServicesModuleWeb(configuration);
        services.AddPaymentsModuleWeb(configuration);
        services.AddBookingModuleWeb(configuration);
        services.AddRentModuleWeb(configuration);
        services.AddDocsSeedModuleWeb(configuration);
        services.AddLeadCaptureModuleWeb(configuration);
        services.AddLeadPipelineModuleWeb(configuration);
        services.AddLeadTasksModuleWeb(configuration);
        services.AddLeadCommModuleWeb(configuration);
        services.AddLeadInsightsModuleWeb(configuration);
        services.AddLeadAiModuleWeb(configuration);
        return services;
    }
}
