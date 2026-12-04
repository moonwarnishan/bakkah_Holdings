using System.Text.RegularExpressions;

namespace BakkahHolding.Application.Settings;

public sealed record ThemeTokenDefinition(
    string Name, string CssVar, string LightDefault, string DarkDefault, string LabelEn, string LabelBn);

/// <summary>
/// The overridable design tokens. Each becomes a CSS custom property (see wwwroot/css/bakkah.css) in
/// :root (light) and [data-theme="dark"] (dark). Admin overrides come from theme.light.* / theme.dark.* settings.
/// </summary>
public static class ThemeTokens
{
    public static readonly IReadOnlyList<ThemeTokenDefinition> All = new List<ThemeTokenDefinition>
    {
        new("primary",        "--primary",         "#E11D2E", "#E11D2E", "Primary (brand red)", "প্রাইমারি (ব্র্যান্ড লাল)"),
        new("primaryDark",    "--primary-dark",    "#B3121F", "#B3121F", "Primary hover", "প্রাইমারি হোভার"),
        new("primaryText",    "--primary-text",    "#E11D2E", "#FF5A66", "Brand red used as text", "লেখা হিসেবে ব্র্যান্ড লাল"),
        new("primaryContrast","--primary-contrast","#FFFFFF", "#FFFFFF", "Text on primary", "প্রাইমারির উপর লেখা"),
        new("ink",            "--ink",             "#15151A", "#F5F4F1", "Main text", "মূল লেখা"),
        new("inkSoft",        "--ink-soft",        "#5B5B66", "#A1A1AA", "Muted text", "হালকা লেখা"),
        new("bg",             "--bg",              "#FFFFFF", "#0B0B0C", "Page background", "পেজের পটভূমি"),
        new("surface",        "--surface",         "#FFFFFF", "#141416", "Card surface", "কার্ডের পৃষ্ঠ"),
        new("surfaceAlt",     "--surface-alt",     "#F5F4F1", "#1B1B1F", "Alternate section background", "বিকল্প সেকশন পটভূমি"),
        new("border",         "--border",          "rgba(0,0,0,0.05)", "rgba(255,255,255,0.12)", "Borders", "বর্ডার"),
        new("headerBg",       "--header-bg",       "rgba(255,255,255,0.85)", "rgba(11,11,12,0.85)", "Header background", "হেডারের পটভূমি"),
        new("footerBg",       "--footer-bg",       "#141416", "#141416", "Footer background", "ফুটারের পটভূমি"),
        new("success",        "--success",         "#16A34A", "#22C55E", "Success", "সফল"),
        new("warning",        "--warning",         "#D97706", "#F59E0B", "Warning", "সতর্কতা"),
        new("danger",         "--danger",          "#DC2626", "#F87171", "Danger", "বিপদ"),
        new("info",           "--info",            "#2563EB", "#60A5FA", "Info", "তথ্য"),
    };

    private static readonly Regex SafeColor = new(
        @"^(#[0-9a-fA-F]{3,8}|(rgb|rgba|hsl|hsla)\(\s*[0-9.]+%?\s*[, ]\s*[0-9.]+%?\s*[, ]\s*[0-9.]+%?\s*([,/]\s*[0-9.]+%?\s*)?\))$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Strict allow-list so an admin-entered value can never break out of a CSS declaration.</summary>
    public static bool IsSafeColor(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 64 && SafeColor.IsMatch(value.Trim());

    private static readonly Regex SafeFont = new(@"^[A-Za-z0-9 ,'""\-]{1,120}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public static bool IsSafeFontFamily(string? value) => !string.IsNullOrWhiteSpace(value) && SafeFont.IsMatch(value);
}
