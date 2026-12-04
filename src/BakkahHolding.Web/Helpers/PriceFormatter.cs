using System.Globalization;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Web;

/// <summary>
/// Compact price text for cards and listings ("85 Lakh", "12.5 Crore", "2.5 Million"). The unit system follows the
/// configured digit grouping (Admin &gt; Settings &gt; Language &amp; currency) and the language (English or Bangla units and
/// digits). Use <see cref="Compact"/> to include the configured currency symbol; <see cref="Format(decimal)"/> returns the
/// amount only, for views that print the symbol themselves.
/// </summary>
public static class PriceFormatter
{
    /// <summary>Amount only, in the current UI language, lakh/crore units.</summary>
    public static string Format(decimal price) =>
        Format(price, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, DigitGrouping.LakhCrore);

    public static string Format(decimal price, string? lang, DigitGrouping grouping)
    {
        var text = grouping == DigitGrouping.LakhCrore ? FormatLakhCrore(price, lang) : FormatInternational(price, lang);
        return Bilingual.IsBangla(lang) ? MoneyFormatter.ToBanglaDigits(text) : text;
    }

    /// <summary>Amount with the configured currency symbol, position, grouping and language.</summary>
    public static string Compact(decimal price, SiteSettingsModel site, string? lang = null)
    {
        lang ??= CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var c = site.Currency;
        var number = Format(price, lang, c.Grouping);
        var symbol = string.IsNullOrWhiteSpace(c.Symbol) ? c.Code : c.Symbol;
        return c.SymbolBefore ? $"{symbol}{(symbol.Length > 1 ? " " : "")}{number}" : $"{number} {symbol}";
    }

    private static string Unit(string? lang, string en, string bn) => Bilingual.Pick(lang, en, bn);

    private static string FormatLakhCrore(decimal price, string? lang)
    {
        if (price >= 1_00_00_000m)
        {
            // Crore, with the Lakh portion folded in as a decimal (100 Lakh = 1 Crore, so this is exact),
            // then whatever's left below a full Lakh is appended separately (e.g. "12.5 Crore 50 Thousand").
            var wholeLakhs = Math.Floor(price / 1_00_000m);
            var croreValue = wholeLakhs / 100m;
            var remainder = price - (wholeLakhs * 1_00_000m);

            var result = $"{FormatTrim(croreValue)} {Unit(lang, "Crore", "কোটি")}";
            if (remainder > 0) result += $" {FormatLakhCrore(remainder, lang)}";
            return result;
        }
        if (price >= 1_00_000m) return FormatUnit(price, 1_00_000m, Unit(lang, "Lakh", "লাখ"));
        if (price >= 1_000m) return FormatUnit(price, 1_000m, Unit(lang, "Thousand", "হাজার"));
        return price.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string FormatInternational(decimal price, string? lang)
    {
        if (price >= 1_000_000_000m) return FormatUnit(price, 1_000_000_000m, Unit(lang, "Billion", "বিলিয়ন"));
        if (price >= 1_000_000m) return FormatUnit(price, 1_000_000m, Unit(lang, "Million", "মিলিয়ন"));
        if (price >= 1_000m) return FormatUnit(price, 1_000m, Unit(lang, "Thousand", "হাজার"));
        return price.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string FormatUnit(decimal price, decimal divisor, string unit) => $"{FormatTrim(price / divisor)} {unit}";

    private static string FormatTrim(decimal value) =>
        // Dividing by a power of 10 is always exact for decimal, so this never loses precision -
        // "0.#########" just trims trailing zeros without rounding away any real difference in value.
        value.ToString("0.#########", CultureInfo.InvariantCulture);
}
