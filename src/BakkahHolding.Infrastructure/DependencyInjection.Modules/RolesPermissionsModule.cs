using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Roles;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M4 - Roles and permissions UI, user role assignment, attribute migration.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class RolesPermissionsModule
{
    public static IServiceCollection AddRolesPermissionsModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Validated, audited role administration with privilege-escalation guards (needs Identity + DbContext).
        services.AddScoped<IRoleAdministrationService, RoleAdministrationService>();
        // G4: review of new catalog permissions for custom roles.
        services.AddScoped<IPermissionCatalogReview, PermissionCatalogSync>();
        return services;
    }
}
