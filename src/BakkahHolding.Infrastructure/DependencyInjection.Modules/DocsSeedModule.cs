using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M10 - Docs, demo seed content, translation review.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class DocsSeedModule
{
    public static IServiceCollection AddDocsSeedModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // M10: register services here.
        return services;
    }
}
