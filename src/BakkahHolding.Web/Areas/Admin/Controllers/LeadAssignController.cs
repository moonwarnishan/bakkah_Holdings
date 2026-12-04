using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Posted shape of the assign form.</summary>
public class LeadAssignForm
{
    public int LeadId { get; set; }
    /// <summary>Empty = unassign.</summary>
    public string? UserId { get; set; }
    public int? TeamId { get; set; }
    public string? Reason { get; set; }
    public string? ReturnUrl { get; set; }
}

/// <summary>Manual and automatic assignment from the lead detail page (needs leads.assign; the lead must also be inside the viewer's scope).</summary>
[Area(AppConstants.Areas.Admin)]
public class LeadAssignController : Controller
{
    private readonly ILeadAssignmentService _assignment;

    public LeadAssignController(ILeadAssignmentService assignment) => _assignment = assignment;

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Assign)]
    public async Task<IActionResult> Assign(LeadAssignForm form, CancellationToken ct)
    {
        var back = this.SafeReturnUrl(form.ReturnUrl, $"/Admin/Leads/Details/{form.LeadId}");
        var reason = form.Reason?.Trim();
        if (reason is { Length: > 1000 })
        {
            TempData["Error"] = "leads.comm.err.noteTooLong";
            return Redirect(back);
        }

        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _assignment.AssignAsync(form.LeadId, form.UserId, form.TeamId, reason, scope, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.comm.assigned";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
        return Redirect(back);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Assign)]
    public async Task<IActionResult> AutoAssign(int leadId, string? returnUrl, CancellationToken ct)
    {
        var back = this.SafeReturnUrl(returnUrl, $"/Admin/Leads/Details/{leadId}");
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _assignment.AutoAssignAsync(leadId, scope, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.comm.autoAssigned";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
        return Redirect(back);
    }
}
