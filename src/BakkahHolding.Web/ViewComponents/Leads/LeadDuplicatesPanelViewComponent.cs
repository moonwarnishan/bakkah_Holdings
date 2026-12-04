using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// LM1: possible duplicates of a lead plus the leads already merged into it. Renders nothing when the lead is not visible to the viewer.
/// Merge and unmerge buttons post to LeadMergeController (leads.merge); they are only hidden here for users without that permission.
/// Invoked as <c>@await Component.InvokeAsync("LeadDuplicatesPanel", new { leadId = Model.Id })</c>.
/// </summary>
public sealed class LeadDuplicatesPanelViewComponent : ViewComponent
{
    private readonly ILeadVisibility _visibility;
    private readonly ILeadDuplicateService _duplicates;
    private readonly ILeadMergeQueries _merged;

    public LeadDuplicatesPanelViewComponent(ILeadVisibility visibility, ILeadDuplicateService duplicates, ILeadMergeQueries merged)
    {
        _visibility = visibility;
        _duplicates = duplicates;
        _merged = merged;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var ct = HttpContext.RequestAborted;
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal);
        if (!await _visibility.CanAccessAsync(leadId, scope, ct))
            return new HtmlContentViewComponentResult(HtmlString.Empty);

        var model = new LeadDuplicatesPanelModel
        {
            LeadId = leadId,
            Candidates = await _duplicates.FindCandidatesAsync(leadId, scope, ct),
            Merged = await _merged.GetMergedIntoAsync(leadId, scope, ct),
            ReturnUrl = "/Admin/Leads/Details/" + leadId + "#duplicates"
        };
        return View(model);
    }
}

public sealed class LeadDuplicatesPanelModel
{
    public int LeadId { get; set; }
    public IReadOnlyList<LeadDuplicateCandidate> Candidates { get; set; } = Array.Empty<LeadDuplicateCandidate>();
    public IReadOnlyList<LeadMergedItem> Merged { get; set; } = Array.Empty<LeadMergedItem>();
    public string ReturnUrl { get; set; } = string.Empty;
}
