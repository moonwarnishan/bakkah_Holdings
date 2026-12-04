using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M3 - Settings CMS: site settings screens, menus CRUD, ISiteSettings refactors.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class SettingsCmsModule
{
    public static IServiceCollection AddSettingsCmsModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<BakkahHolding.Application.Interfaces.IMenuService,
            BakkahHolding.Infrastructure.Services.Menus.MenuService>();
        return services;
    }
}
