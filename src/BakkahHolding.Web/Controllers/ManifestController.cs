using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Application.Settings;

namespace BakkahHolding.Web.Controllers;

/// <summary>
/// The PWA web manifest is generated from the admin-edited site settings (name, tagline, theme colours, language)
/// so it follows branding changes and has an English and a Bangla variant. Public by design.
/// </summary>
[AllowAnonymous]
public class ManifestController : Controller
{
    private readonly ISiteSettings _site;

    public ManifestController(ISiteSettings site) => _site = site;

    [HttpGet("/site.webmanifest")]
    [ResponseCache(Duration = 300, VaryByHeader = "Cookie")]
    public IActionResult Index()
    {
        var s = _site.Current;
        var lang = SiteBrand.Language();
        var name = SiteBrand.Name(s, lang);

        string Token(IReadOnlyDictionary<string, string> map, string key, bool dark)
        {
            if (map != null && map.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
            var def = ThemeTokens.All.First(t => t.Name == key);
            return dark ? def.DarkDefault : def.LightDefault;
        }

        var manifest = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["short_name"] = name.Length <= 14 ? name : name[..14].TrimEnd(),
            ["description"] = s.Branding.Tagline.Get(lang),
            ["start_url"] = "/",
            ["display"] = "standalone",
            ["background_color"] = Token(s.Theme.Light, "bg", false),
            ["theme_color"] = Token(s.Theme.Light, "primary", false),
            ["orientation"] = "portrait-primary",
            ["scope"] = "/",
            ["lang"] = lang,
            ["dir"] = "ltr",
            ["categories"] = new[] { "real estate", "property", "business" },
            ["icons"] = new object[]
            {
                new { type = "image/png", src = "/favicon-192.png", sizes = "192x192", purpose = "any" },
                new { type = "image/png", src = "/favicon-512.png", sizes = "512x512", purpose = "any" },
                new { type = "image/png", src = "/favicon-512.png", sizes = "512x512", purpose = "maskable" }
            },
            ["prefer_related_applications"] = false
        };
        return Content(JsonSerializer.Serialize(manifest), "application/manifest+json");
    }
}
