using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M4 - Roles and permissions UI, user role assignment, attribute migration.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class RolesPermissionsWebModule
{
    public static IServiceCollection AddRolesPermissionsModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // The SuperAdmin bypass reads the role claim in the sign-in cookie, so a removed or changed role must reach
        // the cookie quickly: re-validate the security stamp every minute (the role and deactivation screens also
        // rotate the stamp). One indexed lookup per user per minute.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
        return services;
    }
}
