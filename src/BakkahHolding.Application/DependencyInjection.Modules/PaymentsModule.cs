using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M7 - Payments core: SSLCommerz, ledger, reconciliation, bank transfers.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModuleApplication(this IServiceCollection services)
    {
        // M7: register services here.
        return services;
    }
}
