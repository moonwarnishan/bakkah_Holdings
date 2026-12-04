using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Rent;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M9 - Rent: leases, invoices, reminders.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class RentModule
{
    public static IServiceCollection AddRentModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ILeaseService, LeaseService>();
        services.AddScoped<RentInvoiceService>();
        services.AddScoped<IRentInvoiceService>(sp => sp.GetRequiredService<RentInvoiceService>());
        services.AddScoped<IRentSupportService>(sp => sp.GetRequiredService<RentInvoiceService>());
        services.AddScoped<RentSettlementService>();
        services.AddScoped<IPaymentSettlementHandler, RentSettlementHandler>();
        return services;
    }
}
