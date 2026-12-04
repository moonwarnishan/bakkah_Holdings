using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>LM2: lead tags (bilingual name + design-token color). Permission: leads.settings. Deleting a tag removes it from all leads.</summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Settings)]
public class LeadTagsController : Controller
{
    private readonly ILeadLookupService _lookup;
    private readonly ILocalizer _l;

    public LeadTagsController(ILeadLookupService lookup, ILocalizer l)
    {
        _lookup = lookup;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) => View(await _lookup.GetTagsAsync(true, ct));

    [HttpGet]
    public IActionResult Create() => View("Edit", new LeadTagForm());

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(LeadTagForm form, CancellationToken ct = default) => SaveAsync(form, ct);

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var t = (await _lookup.GetTagsAsync(true, ct)).FirstOrDefault(x => x.Id == id);
        if (t == null) return NotFound();
        return View(new LeadTagForm { Id = t.Id, NameEn = t.NameEn, NameBn = t.NameBn, ColorToken = t.ColorToken, IsActive = t.IsActive });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit(int id, LeadTagForm form, CancellationToken ct = default)
    {
        form.Id = id;
        return SaveAsync(form, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        var result = await _lookup.DeleteTagAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.tagDeleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.pipeline.err.tagNotFound";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(LeadTagForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(form.NameEn))
        {
            if (string.IsNullOrWhiteSpace(form.NameEn)) ModelState.AddModelError(nameof(form.NameEn), _l["leads.pipeline.err.nameRequired"]);
            return View("Edit", form);
        }
        var tag = new LeadTag { Id = form.Id, NameEn = form.NameEn, NameBn = form.NameBn, ColorToken = form.ColorToken, IsActive = form.Id == 0 || form.IsActive };
        var result = await _lookup.SaveTagAsync(tag, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.pipeline.err.tagNotFound"]);
            return View("Edit", form);
        }
        TempData["Success"] = "leads.pipeline.flash.tagSaved";
        return RedirectToAction(nameof(Index));
    }
}
