using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Web.Services.Rent;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M9 - Rent: leases, invoices, reminders.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class RentWebModule
{
    public static IServiceCollection AddRentModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        BakkahHolding.Web.Services.Jobs.BackgroundJobServiceCollectionExtensions.AddBackgroundJobInfrastructure(services);
        services.AddHostedService<RentBackgroundService>();
        return services;
    }
}
