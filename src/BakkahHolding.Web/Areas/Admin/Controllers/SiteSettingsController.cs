using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.SettingsCms;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// Admin configuration screens: Branding, Theme, Contact, Social links, Footer, SEO, Language and currency, Email branding.
/// Each screen is guarded by its own settings.* permission, saves through <see cref="ISettingsCmsService"/>
/// (validation, cache invalidation, audit log) and is bilingual (English + Bangla fields).
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class SiteSettingsController : Controller
{
    private readonly ISettingsCmsService _cms;
    private readonly ILocalizer _l;
    private readonly IBrandAssetStorage _assets;

    public SiteSettingsController(ISettingsCmsService cms, ILocalizer localizer, IBrandAssetStorage assets)
    {
        _cms = cms;
        _l = localizer;
        _assets = assets;
    }

    // ---------------------------------------------------------------------------------------------
    // Hub
    // ---------------------------------------------------------------------------------------------

    [HasPermission(Permissions.Settings.Branding, Permissions.Settings.Theme, Permissions.Settings.Contact,
        Permissions.Settings.Social, Permissions.Settings.Footer, Permissions.Settings.Seo,
        Permissions.Settings.Localization, Permissions.Settings.Email, Permissions.Settings.Menus)]
    public IActionResult Index() => View();

    // ---------------------------------------------------------------------------------------------
    // Generic screens
    // ---------------------------------------------------------------------------------------------

    [HasPermission(Permissions.Settings.Branding)]
    public Task<IActionResult> Branding() => ShowAsync(SettingsScreens.Branding);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Branding)]
    public Task<IActionResult> Branding(IFormCollection form) => SaveAsync(SettingsScreens.Branding, form);

    [HasPermission(Permissions.Settings.Contact)]
    public Task<IActionResult> Contact() => ShowAsync(SettingsScreens.Contact);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Contact)]
    public Task<IActionResult> Contact(IFormCollection form) => SaveAsync(SettingsScreens.Contact, form);

    [HasPermission(Permissions.Settings.Footer)]
    public Task<IActionResult> Footer() => ShowAsync(SettingsScreens.Footer);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Footer)]
    public Task<IActionResult> Footer(IFormCollection form) => SaveAsync(SettingsScreens.Footer, form);

    [HasPermission(Permissions.Settings.Seo)]
    public Task<IActionResult> Seo() => ShowAsync(SettingsScreens.Seo);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Seo)]
    public Task<IActionResult> Seo(IFormCollection form) => SaveAsync(SettingsScreens.Seo, form);

    [HasPermission(Permissions.Settings.Localization)]
    public Task<IActionResult> Localization() => ShowAsync(SettingsScreens.Localization);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Localization)]
    public Task<IActionResult> Localization(IFormCollection form) => SaveAsync(SettingsScreens.Localization, form);

    [HasPermission(Permissions.Settings.Email)]
    public Task<IActionResult> EmailBranding() => ShowAsync(SettingsScreens.EmailBranding);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Email)]
    public Task<IActionResult> EmailBranding(IFormCollection form) => SaveAsync(SettingsScreens.EmailBranding, form);

    // ---------------------------------------------------------------------------------------------
    // Theme
    // ---------------------------------------------------------------------------------------------

    [HasPermission(Permissions.Settings.Theme)]
    public async Task<IActionResult> Theme()
    {
        var values = await _cms.GetAsync(SettingKeys.Groups.Theme, HttpContext.RequestAborted);
        return View(new ThemeFormViewModel { Values = new Dictionary<string, string>(values) });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Theme)]
    public async Task<IActionResult> Theme(IFormCollection form)
    {
        var posted = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var token in ThemeTokens.All)
        {
            posted[SettingKeys.Theme.Light(token.Name)] = LastValue(form, SettingKeys.Theme.Light(token.Name));
            posted[SettingKeys.Theme.Dark(token.Name)] = LastValue(form, SettingKeys.Theme.Dark(token.Name));
        }
        posted[SettingKeys.Theme.FontFamily] = LastValue(form, SettingKeys.Theme.FontFamily);

        var result = await _cms.SaveAsync(SettingKeys.Groups.Theme, posted, HttpContext.RequestAborted);
        if (result.Success)
        {
            TempData["Success"] = _l["settings.saved"];
            return RedirectToAction(nameof(Theme));
        }

        var current = await _cms.GetAsync(SettingKeys.Groups.Theme, HttpContext.RequestAborted);
        var values = new Dictionary<string, string>(current);
        foreach (var (k, v) in posted) values[k] = v ?? "";
        return View(new ThemeFormViewModel { Values = values, Errors = new Dictionary<string, string>(result.Errors) });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Theme)]
    public async Task<IActionResult> ThemeReset()
    {
        await _cms.ResetThemeAsync(HttpContext.RequestAborted);
        TempData["Success"] = _l["settings.theme.resetDone"];
        return RedirectToAction(nameof(Theme));
    }

    // ---------------------------------------------------------------------------------------------
    // Social links (dynamic list)
    // ---------------------------------------------------------------------------------------------

    [HasPermission(Permissions.Settings.Social)]
    public async Task<IActionResult> Social()
    {
        var values = await _cms.GetAsync(SettingKeys.Groups.Social, HttpContext.RequestAborted);
        return View(new SocialFormViewModel { Rows = ParseRows(values.GetValueOrDefault(SettingKeys.Social.Links)) });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Settings.Social)]
    public async Task<IActionResult> Social(IFormCollection form)
    {
        string[] Col(string name) => form[name].Select(v => v ?? "").ToArray();
        var keys = Col("sl_key");
        var urls = Col("sl_url");
        var labelsEn = Col("sl_labelEn");
        var labelsBn = Col("sl_labelBn");

        var rows = new List<SocialRowVm>();
        for (var i = 0; i < keys.Length; i++)
        {
            rows.Add(new SocialRowVm
            {
                Key = keys[i].Trim(),
                Url = i < urls.Length ? urls[i].Trim() : "",
                LabelEn = i < labelsEn.Length ? labelsEn[i].Trim() : "",
                LabelBn = i < labelsBn.Length ? labelsBn[i].Trim() : ""
            });
        }

        var json = JsonSerializer.Serialize(rows.Select(r => new { key = r.Key, url = r.Url, labelEn = r.LabelEn, labelBn = r.LabelBn }));
        var result = await _cms.SaveAsync(SettingKeys.Groups.Social,
            new Dictionary<string, string?> { [SettingKeys.Social.Links] = json }, HttpContext.RequestAborted);

        if (result.Success)
        {
            TempData["Success"] = _l["settings.saved"];
            return RedirectToAction(nameof(Social));
        }
        return View(new SocialFormViewModel { Rows = rows, Error = result.Errors.Values.FirstOrDefault() });
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    private async Task<IActionResult> ShowAsync(SettingsScreen screen)
    {
        var values = await _cms.GetAsync(screen.Group, HttpContext.RequestAborted);
        return View("Screen", BuildModel(screen, new Dictionary<string, string>(values), new Dictionary<string, string>()));
    }

    private async Task<IActionResult> SaveAsync(SettingsScreen screen, IFormCollection form)
    {
        var ct = HttpContext.RequestAborted;
        var posted = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in screen.PostedKeys) posted[key] = LastValue(form, key);

        var uploadErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var spec in screen.AllFields.Where(f => f.Kind == FieldKind.Image))
        {
            var file = form.Files.GetFile("upload:" + spec.Key);
            if (file == null || file.Length == 0) continue;
            var stored = await _assets.SaveAsync(file, ct);
            if (stored.Success) posted[spec.Key] = stored.Path;
            else uploadErrors[spec.Key] = _l[stored.ErrorKey ?? "settings.err.uploadContent"];
        }

        if (uploadErrors.Count == 0)
        {
            var result = await _cms.SaveAsync(screen.Group, posted, ct);
            if (result.Success)
            {
                TempData["Success"] = _l["settings.saved"];
                return RedirectToAction(screen.Action);
            }
            uploadErrors = new Dictionary<string, string>(result.Errors);
        }

        // Show the form again with what the admin typed and the errors.
        var current = await _cms.GetAsync(screen.Group, ct);
        var values = new Dictionary<string, string>(current);
        foreach (var (k, v) in posted) values[k] = v ?? "";
        return View("Screen", BuildModel(screen, values, uploadErrors));
    }

    private static SettingsFormViewModel BuildModel(SettingsScreen screen, Dictionary<string, string> values, Dictionary<string, string> errors) => new()
    {
        Group = screen.Group,
        Action = screen.Action,
        TitleKey = screen.TitleKey,
        DescriptionKey = screen.DescriptionKey,
        Sections = screen.Sections,
        Values = values,
        Errors = errors
    };

    /// <summary>Checkboxes post a hidden "false" plus "true" when ticked; the last value wins.</summary>
    private static string? LastValue(IFormCollection form, string key) =>
        form.TryGetValue(key, out var v) && v.Count > 0 ? v[v.Count - 1] : null;

    private static List<SocialRowVm> ParseRows(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var rows = JsonSerializer.Deserialize<List<SocialRowVm>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return rows ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }
}
