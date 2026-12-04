using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.ViewComponents.Leads;

public sealed class LeadAssignPanelModel
{
    public required Lead Lead { get; init; }
    public string? OwnerName { get; init; }
    public string? TeamName { get; init; }
    public bool CanAssign { get; init; }
    public IReadOnlyList<LeadAssignableUser> Users { get; init; } = Array.Empty<LeadAssignableUser>();
    public IReadOnlyList<LeadTeam> Teams { get; init; } = Array.Empty<LeadTeam>();
    public string ReturnUrl { get; init; } = string.Empty;
}

/// <summary>
/// LM4: owner / team of the lead plus (with leads.assign) the owner picker and the auto-assign button.
/// Renders nothing when the lead is outside the viewer's scope.
/// <c>@await Component.InvokeAsync("LeadAssignPanel", new { leadId = Model.Id })</c>
/// </summary>
public sealed class LeadAssignPanelViewComponent : ViewComponent
{
    private readonly ILeadService _leads;
    private readonly ILeadAssignmentService _assignment;
    private readonly ILeadCommLookupService _pick;
    private readonly IPermissionService _permissions;
    private readonly ILocalizer _l;

    public LeadAssignPanelViewComponent(ILeadService leads, ILeadAssignmentService assignment, ILeadCommLookupService pick, IPermissionService permissions, ILocalizer localizer)
    {
        _leads = leads;
        _assignment = assignment;
        _pick = pick;
        _permissions = permissions;
        _l = localizer;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var ct = HttpContext.RequestAborted;
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal, ct);
        var lead = await _leads.GetAsync(leadId, scope, ct);
        if (lead == null) return Content(string.Empty);

        var canAssign = await _permissions.HasPermissionAsync(UserClaimsPrincipal, Permissions.Leads.Assign, ct);

        string? ownerName = null;
        if (lead.OwnerUserId != null)
            ownerName = (await _pick.GetUserNamesAsync(new[] { lead.OwnerUserId }, ct)).GetValueOrDefault(lead.OwnerUserId);

        var teams = canAssign ? (await _assignment.GetTeamsAsync(ct)).Where(t => t.IsActive || t.Id == lead.TeamId).ToList() : new List<LeadTeam>();
        var model = new LeadAssignPanelModel
        {
            Lead = lead,
            OwnerName = ownerName,
            TeamName = lead.Team?.Name(_l.Language),
            CanAssign = canAssign,
            Users = canAssign ? await _assignment.GetAssignableUsersAsync(ct) : Array.Empty<LeadAssignableUser>(),
            Teams = teams,
            ReturnUrl = $"/Admin/Leads/Details/{leadId}#overview"
        };
        return View(model);
    }
}
