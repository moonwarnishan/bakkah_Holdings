using System.Text;

namespace BakkahHolding.Application.Services.Leads;

/// <summary>
/// Canonical duplicate keys. The ONLY place phone / email are normalized for leads (FOUNDATION-OWNED, unit tested).
/// Phone: digits only, Bangladesh aware. Canonical Bangladesh mobile = "880" + 10 digits (e.g. 8801712345678).
/// Accepted inputs: +8801712345678, 8801712345678, 008801712345678, 01712345678, 1712345678, 01712-345678,
/// "+880 1712 345678", Bangla digits, the typo +88001712345678 (extra 0). Other countries keep their digits (8..15).
/// </summary>
public static class LeadNormalizer
{
    private static readonly char[] PhoneSeparators = { '/', ',', ';', '|' };
    private static readonly System.Text.RegularExpressions.Regex SciNotation = new(@"\d[eE][+-]?\d", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex ExtensionMarker = new(@"(?i)(?<=\d)[\s.\-]*(ext\.?|extn\.?|extension|x)(?![a-z])(?=\s*\d)", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex BdMobile = new(@"^1[3-9]\d{8}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string? NormalizePhone(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        // A pasted pair ("017.. / 018..") yields the first usable number.
        if (input.IndexOfAny(PhoneSeparators) >= 0)
        {
            foreach (var part in input.Split(PhoneSeparators, StringSplitOptions.RemoveEmptyEntries))
            {
                var key = NormalizePhone(part);
                if (key != null) return key;
            }
            return null;
        }

        // Spreadsheet-mangled cells ("1.71234568E+9") are garbage, not numbers.
        if (SciNotation.IsMatch(input)) return null;
        // An extension ("01712345678 ext 12", "x12") is cut off.
        var cut = ExtensionMarker.Match(input);
        if (cut.Success) input = input.Substring(0, cut.Index);
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsDigit(ch))
            {
                var v = System.Globalization.CharUnicodeInfo.GetDecimalDigitValue(ch); // ASCII, Bangla, Arabic-Indic, Persian, full-width ...
                if (v >= 0) sb.Append((char)('0' + v));
            }

        }

        var d = sb.ToString();
        if (d.Length == 0) return null;

        if (d.StartsWith("00", StringComparison.Ordinal)) d = d.Substring(2);

        if (d.StartsWith("880", StringComparison.Ordinal))
        {
            var rest = d.Substring(3);
            if (rest.StartsWith('0')) rest = rest.Substring(1);     // +88001712... typo
            // Mobile numbers are 1[3-9] + 8 digits; anything else starting with 1 is not a Bangladesh number.
            if (rest.StartsWith('1') && !BdMobile.IsMatch(rest)) return null;
            d = "880" + rest;
        }
        else if (d.StartsWith('0') && d.Length is >= 8 and <= 11)
        {
            d = "880" + d.Substring(1);                              // 01712345678, landline 02xxxxxxx / 031xxxxxx
        }
        else if (BdMobile.IsMatch(d))
        {
            d = "880" + d;                                           // 1712345678
        }

        return d.Length is >= 8 and <= 15 ? d : null;
    }

    /// <summary>Trim + lower-case. Returns null when it does not look like an email address.</summary>
    public static string? NormalizeEmail(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var e = input.Trim().ToLowerInvariant();
        if (e.Length > 256 || e.Any(char.IsWhiteSpace)) return null;
        var at = e.IndexOf('@');
        if (at <= 0 || at != e.LastIndexOf('@') || at == e.Length - 1) return null;
        var domain = e.Substring(at + 1);
        if (!domain.Contains('.') || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..")) return null;
        return e;
    }

    /// <summary>Digits for a wa.me link (canonical phone) or null.</summary>
    public static string? ToWhatsAppNumber(string? phone) => NormalizePhone(phone);

    /// <summary>Prefix cells that spreadsheets would execute (= + - @ tab CR) so exported CSV cannot run formulas.</summary>
    public static string CsvSafe(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
    }
}
