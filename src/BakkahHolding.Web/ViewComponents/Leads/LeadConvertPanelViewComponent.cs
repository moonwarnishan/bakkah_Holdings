using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Models.Leads.Insights;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// LM5 conversion panel of the lead page: convert to booking / lease / service request (leads.convert) or the links to what the lead
/// was converted into. Invoked as <c>@await Component.InvokeAsync("LeadConvertPanel", new { leadId = Model.Id })</c>.
/// Renders nothing when the lead is not visible to the viewer; the conversion actions re-check permission and scope.
/// </summary>
public sealed class LeadConvertPanelViewComponent : ViewComponent
{
    private readonly ILeadService _leads;
    private readonly ILeadConversionLookup _lookup;

    public LeadConvertPanelViewComponent(ILeadService leads, ILeadConversionLookup lookup)
    {
        _leads = leads;
        _lookup = lookup;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal, HttpContext.RequestAborted);
        var lead = await _leads.GetAsync(leadId, scope, HttpContext.RequestAborted);
        if (lead == null) return new HtmlContentViewComponentResult(HtmlString.Empty);

        var model = new LeadConvertPanelModel { Lead = lead };
        // The account hint is only useful while the lead can still be converted.
        if (!model.Converted && !lead.IsClosed && lead.AnonymizedAt == null)
            model.Account = await _lookup.PreviewAccountAsync(leadId, scope, HttpContext.RequestAborted);
        return View(model);
    }
}
