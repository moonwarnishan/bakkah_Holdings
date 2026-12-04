using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Domain.Common;

/// <summary>Business rules about what kind of listing a property is. Shared by the UI and the server-side guards.</summary>
public static class ListingRules
{
    /// <summary>
    /// A rent listing: its category name contains "rent", or it has a rent amount but no sale price.
    /// Rent listings can only be leased, never bought through the booking / installment flow.
    /// </summary>
    public static bool IsRentListing(Property p) =>
        p.PropertyCategory?.Name?.Contains("rent", StringComparison.OrdinalIgnoreCase) == true
        || ((p.RentAmount ?? 0) > 0 && p.Price <= 0);
}
