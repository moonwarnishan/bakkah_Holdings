using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M3 - Settings CMS: site settings screens, menus CRUD, ISiteSettings refactors.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class SettingsCmsModule
{
    public static IServiceCollection AddSettingsCmsModuleApplication(this IServiceCollection services)
    {
        services.AddScoped<BakkahHolding.Application.Services.SettingsCms.ISettingsCmsService,
            BakkahHolding.Application.Services.SettingsCms.SettingsCmsService>();
        return services;
    }
}
