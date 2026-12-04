using BakkahHolding.Web.Services.BookingJobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M8 - Booking and installments.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class BookingWebModule
{
    public static IServiceCollection AddBookingModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        BakkahHolding.Web.Services.Jobs.BackgroundJobServiceCollectionExtensions.AddBackgroundJobInfrastructure(services);
        services.AddHostedService<BookingMaintenanceService>();
        return services;
    }
}
