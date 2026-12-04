using System.Text.RegularExpressions;

namespace BakkahHolding.Web.Services.Ai;

/// <summary>
/// Replaces phone numbers and emails with stable tokens ([PHONE_1], [EMAIL_1]) before text leaves the server. The same value always
/// gets the same token. One <see cref="Map"/> lives for ONE AI call; originals never go to the provider and are put back
/// (only tokens this map issued) into the answer that is returned to the signed-in user, who may already see the lead.
/// </summary>
public sealed class AiPiiMasker
{
    private static readonly Regex EmailRx = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // Digits (any script, incl. Bangla), optional leading +, separators space - . ( ). Digit count is checked in code.
    private static readonly Regex PhoneRx = new(@"(?<![\w])\+?\d(?:[\d\s\-.()]{6,}\d)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex TokenRx = new(@"\[(PHONE|EMAIL)_(\d{1,3})\]", RegexOptions.Compiled);

    private readonly bool _enabled;
    private readonly Dictionary<string, string> _byValue = new(StringComparer.Ordinal);   // normalized value -> token
    private readonly Dictionary<string, string> _byToken = new(StringComparer.Ordinal);   // token -> first original text
    private int _phones, _emails;

    public AiPiiMasker(bool enabled) => _enabled = enabled;

    public bool Enabled => _enabled;

    /// <summary>Masks the text when enabled; returns it unchanged otherwise.</summary>
    public string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text) || !_enabled) return text ?? string.Empty;

        var masked = EmailRx.Replace(text, m => Token("EMAIL", m.Value.Trim().ToLowerInvariant(), m.Value, ref _emails));
        masked = PhoneRx.Replace(masked, m =>
        {
            var digits = DigitsOnly(m.Value);
            if (digits.Length < 8 || digits.Length > 15) return m.Value;
            return Token("PHONE", digits, m.Value.Trim(), ref _phones);
        });
        return masked;
    }

    /// <summary>Puts the originals back for tokens issued by this map; unknown tokens stay as typed.</summary>
    public string Unmask(string? text)
    {
        if (string.IsNullOrEmpty(text) || _byToken.Count == 0) return text ?? string.Empty;
        return TokenRx.Replace(text, m => _byToken.TryGetValue(m.Value, out var original) ? original : m.Value);
    }

    private string Token(string kind, string key, string original, ref int counter)
    {
        var composite = kind + ":" + key;
        if (_byValue.TryGetValue(composite, out var existing)) return existing;
        counter++;
        var token = $"[{kind}_{counter}]";
        _byValue[composite] = token;
        _byToken[token] = original.Trim();
        return token;
    }

    private static string DigitsOnly(string s)
    {
        var chars = s.Where(char.IsDigit).Select(c => (char)('0' + (int)char.GetNumericValue(c))).ToArray();
        return new string(chars);
    }

    // ---- fallback extraction (used by field extraction when the model returned nothing usable)

    public static string? FirstEmail(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var m = EmailRx.Match(text);
        return m.Success ? m.Value : null;
    }

    public static string? FirstPhone(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (Match m in PhoneRx.Matches(text))
        {
            var digits = DigitsOnly(m.Value);
            if (digits.Length is >= 8 and <= 15) return m.Value.Trim();
        }
        return null;
    }
}
