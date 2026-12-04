namespace BakkahHolding.Domain.Common;

/// <summary>
/// Bilingual content helper. Every admin-editable content field has an English column (suffix En or the
/// legacy un-suffixed name) and a Bangla column (suffix Bn). <see cref="Pick"/> returns the Bangla text
/// when the current language is "bn" and it is not empty, otherwise falls back to English.
/// </summary>
public static class Bilingual
{
    public const string English = "en";
    public const string Bangla = "bn";

    public static bool IsBangla(string? lang) =>
        !string.IsNullOrEmpty(lang) && lang.StartsWith("bn", StringComparison.OrdinalIgnoreCase);

    public static string Pick(string? lang, string? en, string? bn)
    {
        if (IsBangla(lang) && !string.IsNullOrWhiteSpace(bn)) return bn!;
        return en ?? bn ?? string.Empty;
    }
}
