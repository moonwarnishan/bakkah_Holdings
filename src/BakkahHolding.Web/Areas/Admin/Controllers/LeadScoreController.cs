using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM5 manual score override from the lead page (and "Apply score" of the AI panel, which is just this normal POST).
/// Needs leads.edit; the lead must be inside the viewer's scope (otherwise "not found").
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadScoreController : Controller
{
    private readonly ILeadScoringService _scoring;

    public LeadScoreController(ILeadScoringService scoring) => _scoring = scoring;

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> SetManual(int leadId, int? score, LeadTemperature? temperature, bool clear, string? returnUrl)
    {
        var fallback = "/Admin/Leads/Details/" + leadId.ToString(CultureInfo.InvariantCulture) + "#score";
        var back = this.SafeReturnUrl(returnUrl, fallback);

        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var result = await _scoring.SetManualAsync(leadId, score, temperature, clear, scope, this.CurrentUserId(), HttpContext.RequestAborted);

        if (result.Success) TempData["Success"] = clear ? "leads.insights.score.cleared" : "leads.insights.score.saved";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
        return Redirect(back);
    }
}
