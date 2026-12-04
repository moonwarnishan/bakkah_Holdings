using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>LM2: lost reasons offered when a lead moves to a Lost stage. Permission: leads.settings.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadLostReasonsController : Controller
{
    private readonly ILeadLookupService _lookup;
    private readonly ILocalizer _l;

    public LeadLostReasonsController(ILeadLookupService lookup, ILocalizer l)
    {
        _lookup = lookup;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) => View(await _lookup.GetLostReasonsAsync(true, ct));

    [HttpGet]
    public IActionResult Create() => View("Edit", new LeadLostReasonForm());

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(LeadLostReasonForm form, CancellationToken ct = default) => SaveAsync(form, ct);

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var r = (await _lookup.GetLostReasonsAsync(true, ct)).FirstOrDefault(x => x.Id == id);
        if (r == null) return NotFound();
        return View(new LeadLostReasonForm { Id = r.Id, NameEn = r.NameEn, NameBn = r.NameBn, IsActive = r.IsActive });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, LeadLostReasonForm form, CancellationToken ct = default)
    {
        form.Id = id;
        return SaveAsync(form, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        var result = await _lookup.DeleteLostReasonAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.lostReasonDeleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.pipeline.err.lostReasonNotFound";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadLostReasonForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(form.NameEn))
        {
            if (string.IsNullOrWhiteSpace(form.NameEn)) ModelState.AddModelError(nameof(form.NameEn), _l["leads.pipeline.err.nameRequired"]);
            return View("Edit", form);
        }
        var reason = new LeadLostReason { Id = form.Id, NameEn = form.NameEn, NameBn = form.NameBn, IsActive = form.Id == 0 || form.IsActive };
        var result = await _lookup.SaveLostReasonAsync(reason, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.pipeline.err.lostReasonNotFound"]);
            return View("Edit", form);
        }
        TempData["Success"] = "leads.pipeline.flash.lostReasonSaved";
        return RedirectToAction(nameof(Index));
    }
}
