using System.Net;
using System.Text;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;

namespace BakkahHolding.Web.ViewComponents;

/// <summary>
/// Emits the admin-configured theme as CSS custom properties in a CSP-nonce'd &lt;style&gt; element:
/// <c>:root</c> (light), <c>[data-theme="dark"]</c> and a prefers-color-scheme fallback when no theme is chosen.
/// Put it in &lt;head&gt; AFTER bakkah.css: <c>@await Component.InvokeAsync("ThemeStyle")</c>.
/// Values are re-validated against a strict allow-list so a stored value can never inject CSS.
/// </summary>
public sealed class ThemeStyleViewComponent : ViewComponent
{
    private readonly ISiteSettings _settings;

    public ThemeStyleViewComponent(ISiteSettings settings) => _settings = settings;

    public IViewComponentResult Invoke()
    {
        var css = BuildCss(_settings.Current.Theme);
        var nonce = HttpContext.Items["CSPNonce"] as string;
        var attr = string.IsNullOrEmpty(nonce) ? "" : $" nonce=\"{WebUtility.HtmlEncode(nonce)}\"";
        return new HtmlContentViewComponentResult(new HtmlString($"<style id=\"bk-theme-vars\"{attr}>{css}</style>"));
    }

    public static string BuildCss(ThemeSettings theme)
    {
        var sb = new StringBuilder();

        string Declarations(IReadOnlyDictionary<string, string> values, bool dark)
        {
            var d = new StringBuilder();
            foreach (var token in ThemeTokens.All)
            {
                var value = values.TryGetValue(token.Name, out var v) && ThemeTokens.IsSafeColor(v)
                    ? v.Trim()
                    : (dark ? token.DarkDefault : token.LightDefault);
                d.Append(token.CssVar).Append(':').Append(value).Append(';');
            }
            return d.ToString();
        }

        sb.Append(":root{").Append(Declarations(theme.Light, false));
        if (ThemeTokens.IsSafeFontFamily(theme.FontFamily)) sb.Append("--font-sans:").Append(theme.FontFamily).Append(';');
        sb.Append('}');

        var dark = Declarations(theme.Dark, true);
        sb.Append("[data-theme=\"dark\"]{").Append(dark).Append('}');
        sb.Append("@media (prefers-color-scheme:dark){:root:not([data-theme=\"light\"]):not([data-theme=\"dark\"]){").Append(dark).Append("}}");
        return sb.ToString();
    }
}
