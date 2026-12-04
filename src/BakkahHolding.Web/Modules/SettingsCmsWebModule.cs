using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M3 - Settings CMS: site settings screens, menus CRUD, ISiteSettings refactors.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class SettingsCmsWebModule
{
    public static IServiceCollection AddSettingsCmsModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<BakkahHolding.Web.Services.SettingsCms.IBrandAssetStorage,
            BakkahHolding.Web.Services.SettingsCms.BrandAssetStorage>();
        return services;
    }
}
