using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM2: the Lead settings hub (cards linking to every lead configuration screen; each card is hidden unless the viewer holds
/// the permission of its target and the target action is guarded again). Owns one setting: BoardCardsPerColumn. The settings
/// model is shared: this screen loads the whole object, changes only its own field and saves.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadSettingsController : Controller
{
    private readonly ILeadSettingsService _settings;

    public LeadSettingsController(ILeadSettingsService settings) => _settings = settings;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        var model = await _settings.GetAsync(ct);
        return View(new LeadSettingsHubViewModel { BoardCardsPerColumn = model.BoardCardsPerColumn });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int boardCardsPerColumn, CancellationToken ct = default)
    {
        var model = await _settings.GetAsync(ct);
        // GetAsync returns a clone of the full shared model: change only the field this screen owns.
        model.BoardCardsPerColumn = Math.Clamp(boardCardsPerColumn, 10, 100);
        await _settings.SaveAsync(model, this.CurrentUserId(), ct);
        TempData["Success"] = "leads.pipeline.flash.settingsSaved";
        return RedirectToAction(nameof(Index));
    }
}
