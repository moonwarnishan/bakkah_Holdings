using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M10 - Docs, demo seed content, translation review.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class DocsSeedWebModule
{
    public static IServiceCollection AddDocsSeedModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // M10: register services here.
        return services;
    }
}
