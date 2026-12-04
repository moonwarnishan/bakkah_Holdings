using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.ServiceMarketplace;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M6 - Services marketplace: catalog, requests, providers.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class ServicesModule
{
    public static IServiceCollection AddServicesModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IServiceCatalogService, ServiceCatalogService>();
        services.AddScoped<ServiceRequestNotifier>();
        services.AddScoped<IServiceRequestService, ServiceRequestService>();
        services.AddScoped<IPaymentSettlementHandler, ServicePaymentSettlementHandler>();
        return services;
    }
}
