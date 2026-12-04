using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// Presentation rules for a property listing shared by the public views: sale or rent, which amount to show
/// and whether the Book / Rent actions apply. Pure functions, no business data.
/// </summary>
public static class PropertyDisplay
{
    /// <summary>A rent listing: category name contains "rent", or it has a rent amount but no sale price.</summary>
    public static bool IsRent(Property p) => BakkahHolding.Domain.Common.ListingRules.IsRentListing(p);

    /// <summary>The amount to show: the rent amount for rent listings (falls back to Price), otherwise Price.</summary>
    public static decimal Amount(Property p) => IsRent(p) && (p.RentAmount ?? 0) > 0 ? p.RentAmount!.Value : p.Price;

    /// <summary>Localization key of the rent period ("public.rent.period.monthly" ...), or null for sale listings.</summary>
    public static string? PeriodKey(Property p)
    {
        if (!IsRent(p)) return null;
        return (p.RentPeriod ?? RentPeriod.Monthly) switch
        {
            RentPeriod.Quarterly => "public.rent.period.quarterly",
            RentPeriod.Yearly => "public.rent.period.yearly",
            _ => "public.rent.period.monthly"
        };
    }

    /// <summary>True when a visitor can start a booking: active, available, priced sale listing.</summary>
    public static bool CanBook(Property p) =>
        p.IsActive && p.Status == PropertyStatus.Available && !IsRent(p) && p.Price > 0;

    /// <summary>True when the listing can be rented: active, available rent listing.</summary>
    public static bool CanRent(Property p) =>
        p.IsActive && p.Status == PropertyStatus.Available && IsRent(p);

    /// <summary>Localization key for the status badge, or null when Available.</summary>
    public static string? StatusKey(Property p) => p.Status switch
    {
        PropertyStatus.Sold => "public.status.sold",
        PropertyStatus.Rented => "public.status.rented",
        PropertyStatus.Reserved => "public.status.reserved",
        PropertyStatus.Pending => "public.status.pending",
        _ => null
    };

    /// <summary>Digits-only phone for tel: / wa.me links.</summary>
    public static string Digits(string? value, bool allowPlus = false) =>
        new((value ?? "").Where(c => char.IsDigit(c) || (allowPlus && c == '+')).ToArray());
}
