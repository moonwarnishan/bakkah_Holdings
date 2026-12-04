using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M8 - Booking and installments.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// </summary>
public static class BookingModule
{
    public static IServiceCollection AddBookingModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<BookingStateService>();
        services.AddScoped<IBookingService, BookingService>();
        services.AddScoped<IInstallmentService, InstallmentService>();
        services.AddScoped<BookingQuoteService>();
        services.AddScoped<InstallmentReminderService>();

        // One settlement handler per payment purpose (M7 invokes the handlers whose Purpose matches).
        services.AddScoped<IPaymentSettlementHandler, DepositSettlementHandler>();
        services.AddScoped<IPaymentSettlementHandler, FullPaymentSettlementHandler>();
        services.AddScoped<IPaymentSettlementHandler, InstallmentSettlementHandler>();
        return services;
    }
}
