using Microsoft.Extensions.DependencyInjection;

namespace BakkahHolding.Application.Modules;

/// <summary>
/// M8 - Booking and installments.
/// Register this module's Application-layer services here (interfaces are in Interfaces/Modules/*.cs).
/// Already called from AddApplicationServices(); only edit the body of this method.
/// </summary>
public static class BookingModule
{
    public static IServiceCollection AddBookingModuleApplication(this IServiceCollection services)
    {
        // M8: register services here.
        return services;
    }
}
