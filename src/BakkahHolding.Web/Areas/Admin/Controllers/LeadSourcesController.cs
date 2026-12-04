using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>LM2: lead sources (seeded system sources plus admin-defined ones). Permission: leads.settings.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadSourcesController : Controller
{
    private readonly ILeadLookupService _lookup;
    private readonly ILocalizer _l;

    public LeadSourcesController(ILeadLookupService lookup, ILocalizer l)
    {
        _lookup = lookup;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) => View(await _lookup.GetSourcesAsync(true, ct));

    [HttpGet]
    public IActionResult Create() => View("Edit", new LeadSourceForm());

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(LeadSourceForm form, CancellationToken ct = default) => SaveAsync(form, ct);

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var s = (await _lookup.GetSourcesAsync(true, ct)).FirstOrDefault(x => x.Id == id);
        if (s == null) return NotFound();
        return View(new LeadSourceForm { Id = s.Id, Code = s.Code, IsSystem = s.IsSystem, NameEn = s.NameEn, NameBn = s.NameBn, Kind = s.Kind, IsActive = s.IsActive });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, LeadSourceForm form, CancellationToken ct = default)
    {
        form.Id = id;
        return SaveAsync(form, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        var result = await _lookup.DeleteSourceAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.sourceDeleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.pipeline.err.sourceNotFound";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadSourceForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(form.NameEn))
        {
            if (string.IsNullOrWhiteSpace(form.NameEn)) ModelState.AddModelError(nameof(form.NameEn), _l["leads.pipeline.err.nameRequired"]);
            return View("Edit", form);
        }
        var source = new LeadSource { Id = form.Id, NameEn = form.NameEn, NameBn = form.NameBn, Kind = form.Kind, IsActive = form.Id == 0 || form.IsActive };
        var result = await _lookup.SaveSourceAsync(source, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.pipeline.err.sourceNotFound"]);
            if (form.Id > 0)
            {
                var current = (await _lookup.GetSourcesAsync(true, ct)).FirstOrDefault(x => x.Id == form.Id);
                if (current != null) { form.Code = current.Code; form.IsSystem = current.IsSystem; }
            }
            return View("Edit", form);
        }
        TempData["Success"] = "leads.pipeline.flash.sourceSaved";
        return RedirectToAction(nameof(Index));
    }
}
