using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM1: settings of lead capture (reopen window, consent, import limit, duplicate score bump). The settings model is one object: this
/// screen loads all of it and changes ONLY its own fields, so the SLA, scoring and assignment fields owned by other modules survive.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadCaptureSettingsController : Controller
{
    private readonly ILeadSettingsService _settings;

    public LeadCaptureSettingsController(ILeadSettingsService settings) => _settings = settings;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var s = await _settings.GetAsync(HttpContext.RequestAborted);
        return View(new LeadCaptureSettingsForm
        {
            ReopenWindowDays = s.ReopenWindowDays,
            RequireConsent = s.RequireConsent,
            ConsentTextEn = s.ConsentTextEn,
            ConsentTextBn = s.ConsentTextBn,
            ConsentVersion = s.ConsentVersion,
            ImportMaxRows = s.ImportMaxRows,
            DuplicateScoreBump = s.DuplicateScoreBump
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(LeadCaptureSettingsForm form)
    {
        if (string.IsNullOrWhiteSpace(form.ConsentTextEn)) ModelState.AddModelError(nameof(form.ConsentTextEn), "leads.capture.err.consentTextRequired");
        if (string.IsNullOrWhiteSpace(form.ConsentTextBn)) ModelState.AddModelError(nameof(form.ConsentTextBn), "leads.capture.err.consentTextRequired");
        if (!ModelState.IsValid) return View("Index", form);

        var model = await _settings.GetAsync(HttpContext.RequestAborted);
        var textChanged = !string.Equals(model.ConsentTextEn, form.ConsentTextEn.Trim(), StringComparison.Ordinal)
            || !string.Equals(model.ConsentTextBn, form.ConsentTextBn.Trim(), StringComparison.Ordinal);
        var versionTyped = (form.ConsentVersion ?? string.Empty).Trim();

        model.ReopenWindowDays = form.ReopenWindowDays;
        model.RequireConsent = form.RequireConsent;
        model.ConsentTextEn = form.ConsentTextEn.Trim();
        model.ConsentTextBn = form.ConsentTextBn.Trim();
        model.ImportMaxRows = form.ImportMaxRows;
        model.DuplicateScoreBump = form.DuplicateScoreBump;

        // The version is stored on every consent record: a changed text always gets a new version, even when the admin forgot to bump it.
        if (textChanged && string.Equals(versionTyped, model.ConsentVersion, StringComparison.Ordinal))
            model.ConsentVersion = int.TryParse(versionTyped, out var n) ? (n + 1).ToString() : DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
        else if (!string.IsNullOrEmpty(versionTyped))
            model.ConsentVersion = versionTyped;

        await _settings.SaveAsync(model, this.CurrentUserId(), HttpContext.RequestAborted);
        TempData["Success"] = "leads.capture.settings.saved";
        return RedirectToAction(nameof(Index));
    }
}
