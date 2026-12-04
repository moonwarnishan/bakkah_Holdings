using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// LM1: every submission that created or merged into the lead (source trail) and the consent records. Renders nothing when the lead
/// is not visible to the viewer. Invoked as <c>@await Component.InvokeAsync("LeadSourceHistoryPanel", new { leadId = Model.Id })</c>.
/// </summary>
public sealed class LeadSourceHistoryPanelViewComponent : ViewComponent
{
    private readonly ILeadVisibility _visibility;
    private readonly ILeadService _leads;

    public LeadSourceHistoryPanelViewComponent(ILeadVisibility visibility, ILeadService leads)
    {
        _visibility = visibility;
        _leads = leads;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var ct = HttpContext.RequestAborted;
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal);
        if (!await _visibility.CanAccessAsync(leadId, scope, ct))
            return new HtmlContentViewComponentResult(HtmlString.Empty);

        return View(new LeadSourceHistoryPanelModel
        {
            LeadId = leadId,
            History = await _leads.GetSourceHistoryAsync(leadId, scope, ct),
            Consents = await _leads.GetConsentsAsync(leadId, scope, ct)
        });
    }
}

public sealed class LeadSourceHistoryPanelModel
{
    public int LeadId { get; set; }
    public IReadOnlyList<LeadSourceHistory> History { get; set; } = Array.Empty<LeadSourceHistory>();
    public IReadOnlyList<LeadConsent> Consents { get; set; } = Array.Empty<LeadConsent>();
}
