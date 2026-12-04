using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M9 - Rent: leases, invoices, reminders.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class RentModule
{
    public static IServiceCollection AddRentModuleApplication(this IServiceCollection services)
    {
        // M9: register services here.
        return services;
    }
}
