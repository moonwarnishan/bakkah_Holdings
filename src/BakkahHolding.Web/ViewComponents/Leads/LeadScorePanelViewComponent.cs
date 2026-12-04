using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Models.Leads.Insights;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// LM5 score panel of the lead page: score, temperature, "why this score" and the manual override form.
/// Invoked as <c>@await Component.InvokeAsync("LeadScorePanel", new { leadId = Model.Id })</c>. Renders nothing when the lead is not
/// visible to the viewer (the lead is loaded through ILeadService.GetAsync with the viewer's scope). The form posts to
/// LeadScoreController.SetManual, which is the real permission guard (leads.edit).
/// </summary>
public sealed class LeadScorePanelViewComponent : ViewComponent
{
    private readonly ILeadService _leads;
    private readonly ILeadScoreExplainer _explainer;
    private readonly ILeadSettingsService _settings;

    public LeadScorePanelViewComponent(ILeadService leads, ILeadScoreExplainer explainer, ILeadSettingsService settings)
    {
        _leads = leads;
        _explainer = explainer;
        _settings = settings;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal, HttpContext.RequestAborted);
        var lead = await _leads.GetAsync(leadId, scope, HttpContext.RequestAborted);
        if (lead == null) return new HtmlContentViewComponentResult(HtmlString.Empty);

        var settings = await _settings.GetAsync(HttpContext.RequestAborted);
        var model = new LeadScorePanelModel
        {
            Lead = lead,
            Explanation = await _explainer.ExplainAsync(leadId, scope, HttpContext.RequestAborted),
            WarmThreshold = settings.WarmScoreThreshold,
            HotThreshold = settings.HotScoreThreshold,
            ReturnUrl = "/Admin/Leads/Details/" + leadId + "#score"
        };
        return View(model);
    }
}
