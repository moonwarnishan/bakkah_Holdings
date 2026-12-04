using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.Payments;

namespace BakkahHolding.Infrastructure.Modules;

/// <summary>
/// M7 - Payments core: SSLCommerz, ledger, reconciliation, bank transfers.
/// Register this module's Infrastructure services (implementations that need ApplicationDbContext / Identity) here.
/// Already called from AddInfrastructureServices(); only edit the body of this method.
/// The ISslCommerzGateway implementation (typed HttpClient) is registered by the Web stub.
/// </summary>
public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModuleInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // One PaymentService instance per scope serves IPaymentService and IPaymentAdminService, and is shared
        // with the bank transfer service so both use the same DbContext and settlement path.
        services.AddScoped<PaymentService>();
        services.AddScoped<IPaymentService>(sp => sp.GetRequiredService<PaymentService>());
        services.AddScoped<IPaymentAdminService>(sp => sp.GetRequiredService<PaymentService>());
        services.AddScoped<IPaymentLedgerService, PaymentLedgerService>();
        services.AddScoped<IPaymentPurposeResolver, PaymentPurposeResolver>();
        services.AddScoped<IBankTransferService, BankTransferService>();
        services.AddScoped<IReportingService, ReportingService>();
        return services;
    }
}
