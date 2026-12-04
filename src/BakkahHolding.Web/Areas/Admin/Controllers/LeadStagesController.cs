using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>LM2: admin-defined ordered bilingual pipeline stages (type flag Open / Won / Lost). Permission: leads.settings.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadStagesController : Controller
{
    private readonly ILeadLookupService _lookup;
    private readonly ILocalizer _l;

    public LeadStagesController(ILeadLookupService lookup, ILocalizer l)
    {
        _lookup = lookup;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) =>
        View(new LeadStagesIndexViewModel { Stages = await _lookup.GetStagesAsync(true, ct) });

    [HttpGet]
    public IActionResult Create() => View("Edit", new LeadStageForm());

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(LeadStageForm form, CancellationToken ct = default) => SaveAsync(form, ct);

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var s = await _lookup.GetStageAsync(id, ct);
        if (s == null) return NotFound();
        return View(new LeadStageForm
        {
            Id = s.Id, Code = s.Code, IsSystem = s.IsSystem, NameEn = s.NameEn, NameBn = s.NameBn, Type = s.Type,
            ColorToken = s.ColorToken, WinProbability = s.WinProbability, IsDefault = s.IsDefault, IsActive = s.IsActive
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, LeadStageForm form, CancellationToken ct = default)
    {
        form.Id = id;
        return SaveAsync(form, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, int reassignToStageId, CancellationToken ct = default)
    {
        var result = await _lookup.DeleteStageAsync(id, reassignToStageId, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.stageDeleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.stageNotFound";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Posted list of stage ids in the new order (the up / down buttons post the full list with two ids swapped).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reorder(List<int> ids, CancellationToken ct = default)
    {
        var result = await _lookup.ReorderStagesAsync(ids ?? new List<int>(), this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.stagesReordered";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.stageNotFound";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadStageForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(form.NameEn))
        {
            if (string.IsNullOrWhiteSpace(form.NameEn)) ModelState.AddModelError(nameof(form.NameEn), _l["leads.pipeline.err.nameRequired"]);
            return View("Edit", form);
        }
        if (form.Id > 0)
        {
            var current = await _lookup.GetStageAsync(form.Id, ct);
            if (current == null) return NotFound();
            // The type of a system stage is fixed (its field is rendered read-only and is not posted).
            if (current.IsSystem) form.Type = current.Type;
        }
        var stage = new LeadStage
        {
            Id = form.Id,
            NameEn = form.NameEn,
            NameBn = form.NameBn,
            Type = form.Type,
            ColorToken = form.ColorToken,
            WinProbability = form.WinProbability,
            IsDefault = form.IsDefault,
            IsActive = form.Id == 0 || form.IsActive
        };
        var result = await _lookup.SaveStageAsync(stage, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.err.stageNotFound"]);
            // Re-read the immutable fields so the form does not lose them on redisplay.
            if (form.Id > 0)
            {
                var current = await _lookup.GetStageAsync(form.Id, ct);
                if (current != null) { form.Code = current.Code; form.IsSystem = current.IsSystem; }
            }
            return View("Edit", form);
        }
        TempData["Success"] = "leads.pipeline.flash.stageSaved";
        return RedirectToAction(nameof(Index));
    }
}
