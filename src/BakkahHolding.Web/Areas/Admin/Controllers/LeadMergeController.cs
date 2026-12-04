using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM1: manual merge / unmerge of duplicate leads (targets of the duplicates panel buttons). Automatic merging of new submissions
/// needs no human step; this is for the cases where the same person was entered twice with different contact details.
/// Both leads must be inside the caller's scope; an out-of-scope lead behaves like a missing lead.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Merge)]
public class LeadMergeController : Controller
{
    private readonly ILeadDuplicateService _duplicates;

    public LeadMergeController(ILeadDuplicateService duplicates) => _duplicates = duplicates;

    /// <summary>Merges <paramref name="secondaryId"/> into <paramref name="primaryId"/> (the primary keeps the lead number).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Merge(int primaryId, int secondaryId, string? returnUrl)
    {
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var result = await _duplicates.MergeAsync(primaryId, secondaryId, scope, this.CurrentUserId(), HttpContext.RequestAborted);

        if (result.Success) TempData["Success"] = "leads.capture.merge.done";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.saveConflict";

        return LocalRedirect(this.SafeReturnUrl(returnUrl, "/Admin/Leads/Details/" + primaryId + "#source-history"));
    }

    /// <summary>Restores a lead that was merged away (fails when its contact now belongs to another open lead).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Unmerge(int secondaryId, string? returnUrl)
    {
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var result = await _duplicates.UnmergeAsync(secondaryId, scope, this.CurrentUserId(), HttpContext.RequestAborted);

        if (result.Success) TempData["Success"] = "leads.capture.unmerge.done";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.saveConflict";

        return LocalRedirect(this.SafeReturnUrl(returnUrl, "/Admin/Leads/Details/" + secondaryId + "#source-history"));
    }
}
