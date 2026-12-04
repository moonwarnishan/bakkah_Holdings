using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>FOUNDATION-OWNED. Calls every module's Application registration.</summary>
public static class ModulesRegistration
{
    public static IServiceCollection AddApplicationModules(this IServiceCollection services)
    {
        services.AddPublicSiteModuleApplication();
        services.AddDashboardsModuleApplication();
        services.AddSettingsCmsModuleApplication();
        services.AddRolesPermissionsModuleApplication();
        services.AddTeamModuleApplication();
        services.AddServicesModuleApplication();
        services.AddPaymentsModuleApplication();
        services.AddBookingModuleApplication();
        services.AddRentModuleApplication();
        services.AddDocsSeedModuleApplication();
        services.AddLeadCaptureModuleApplication();
        services.AddLeadPipelineModuleApplication();
        services.AddLeadTasksModuleApplication();
        services.AddLeadCommModuleApplication();
        services.AddLeadInsightsModuleApplication();
        services.AddLeadAiModuleApplication();
        return services;
    }
}
