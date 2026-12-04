using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Web.ViewModels;

/// <summary>Lookup data for the property filter popup and the listing page filters.</summary>
public class PropertyFilterOptions
{
    public IEnumerable<PropertyMainType> MainTypes { get; set; } = new List<PropertyMainType>();
    public IEnumerable<PropertyType> Types { get; set; } = new List<PropertyType>();

    /// <summary>Price preset values in the site currency (labels are produced by <see cref="PricePresetsFor"/>).</summary>
    public static readonly long[] PricePresetValues =
    {
        1_000_000, 2_500_000, 5_000_000, 7_500_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000
    };

    /// <summary>
    /// Presets with labels that carry the configured currency symbol, position, grouping and language
    /// (for example "৳ 10 Lakh" or "$ 1 Million"). Prefer this overload in views: <c>PropertyFilterOptions.PricePresetsFor(Site, Lang)</c>.
    /// </summary>
    public static IReadOnlyList<(long Value, string Label)> PricePresetsFor(SiteSettingsModel site, string? lang) =>
        PricePresetValues.Select(v => (v, PriceFormatter.Compact(v, site, lang))).ToList();

    /// <summary>
    /// Presets without a currency symbol, in the current UI language and lakh/crore units, for views that print the
    /// symbol themselves. Kept so existing views compile; new code should use <see cref="PricePresetsFor"/>.
    /// </summary>
    public static (long Value, string Label)[] PricePresets =>
        PricePresetValues.Select(v => (v, PriceFormatter.Format(v))).ToArray();

    /// <summary>Sub-types as JSON for the client-side "Sub type follows Type" behaviour.</summary>
    public object TypesForClient() =>
        Types.Select(t => new { id = t.Id, name = t.Name, slug = t.Slug, mainTypeId = t.PropertyMainTypeId });
}
