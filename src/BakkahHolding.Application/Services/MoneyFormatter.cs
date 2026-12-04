using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Application.Services;

/// <summary>Formats money from the configured currency: symbol, position, grouping (international or lakh/crore), decimals.</summary>
public sealed class MoneyFormatter : IMoneyFormatter
{
    private const string BanglaDigits = "০১২৩৪৫৬৭৮৯";
    private readonly ISiteSettings _settings;

    public MoneyFormatter(ISiteSettings settings) => _settings = settings;

    public string Format(decimal amount, string? lang = null, string? currencyCode = null)
    {
        var c = _settings.Current.Currency;
        lang ??= CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var number = FormatNumber(amount, c.Grouping, c.Decimals);
        if (Bilingual.IsBangla(lang)) number = ToBanglaDigits(number);

        // A different currency than the configured one is shown with its ISO code instead of the symbol.
        var symbol = string.IsNullOrWhiteSpace(currencyCode) || string.Equals(currencyCode, c.Code, StringComparison.OrdinalIgnoreCase)
            ? (string.IsNullOrWhiteSpace(c.Symbol) ? c.Code : c.Symbol)
            : currencyCode.ToUpperInvariant();

        return c.SymbolBefore ? $"{symbol}{(symbol.Length > 1 ? " " : "")}{number}" : $"{number} {symbol}";
    }

    public static string FormatNumber(decimal amount, DigitGrouping grouping, int decimals)
    {
        var negative = amount < 0;
        var rounded = Math.Round(Math.Abs(amount), decimals, MidpointRounding.AwayFromZero);
        var text = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);
        var parts = text.Split('.');
        var intPart = parts[0];
        var frac = parts.Length > 1 ? parts[1] : "";

        string grouped;
        if (grouping == DigitGrouping.International || intPart.Length <= 3)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < intPart.Length; i++)
            {
                if (i > 0 && (intPart.Length - i) % 3 == 0) sb.Append(',');
                sb.Append(intPart[i]);
            }
            grouped = sb.ToString();
        }
        else
        {
            // 12,34,56,789: last three digits, then groups of two
            var last3 = intPart[^3..];
            var rest = intPart[..^3];
            var sb = new StringBuilder();
            for (var i = 0; i < rest.Length; i++)
            {
                if (i > 0 && (rest.Length - i) % 2 == 0) sb.Append(',');
                sb.Append(rest[i]);
            }
            grouped = sb + "," + last3;
        }

        var result = frac.Length > 0 ? grouped + "." + frac : grouped;
        return negative ? "-" + result : result;
    }

    public static string ToBanglaDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(ch is >= '0' and <= '9' ? BanglaDigits[ch - '0'] : ch);
        return sb.ToString();
    }
}

/// <summary>Data Protection backed <see cref="ISecretProtector"/> (keys persisted by the host).</summary>
public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider) =>
        _protector = provider.CreateProtector("BakkahHolding.SiteSettings.Secrets.v1");

    public string Protect(string plain) => _protector.Protect(plain);

    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try { return _protector.Unprotect(protectedValue); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }
}
