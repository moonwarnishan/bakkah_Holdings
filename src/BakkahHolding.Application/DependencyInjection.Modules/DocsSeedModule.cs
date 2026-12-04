using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M10 - Docs, demo seed content, translation review.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class DocsSeedModule
{
    public static IServiceCollection AddDocsSeedModuleApplication(this IServiceCollection services)
    {
        // M10: register services here.
        return services;
    }
}
