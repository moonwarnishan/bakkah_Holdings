using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Payments;

namespace BakkahHolding.Web.Modules;

/// <summary>
/// M7 - Payments core: SSLCommerz, ledger, reconciliation, bank transfers.
/// Register Web-layer services here (hosted BackgroundServices, typed HttpClients, options, filters).
/// Already called from Program.cs through ModulesRegistration; only edit the body of this method.
/// </summary>
public static class PaymentsWebModule
{
    /// <summary>Named rate limit policy used by the gateway callback endpoints.</summary>
    public const string CallbackRateLimitPolicy = "payment-callback";

    public static IServiceCollection AddPaymentsModuleWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // Typed HttpClient for the gateway. The default HttpClient request logger is removed on purpose: the
        // validation / query / refund endpoints take the store password in the query string and the default
        // logger would write the full URL to the log.
        services.AddHttpClient<ISslCommerzGateway, SslCommerzClient>()
            .RemoveAllLoggers();

        services.AddSingleton<ReceiptStorage>();
        BakkahHolding.Web.Services.Jobs.BackgroundJobServiceCollectionExtensions.AddBackgroundJobInfrastructure(services);
        services.AddHostedService<PaymentReconciliationService>();

        // Additive to the site-wide limiter: the gateway only needs a few calls per transaction.
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(CallbackRateLimitPolicy, httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    "payment-callback:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));
        });

        return services;
    }
}
