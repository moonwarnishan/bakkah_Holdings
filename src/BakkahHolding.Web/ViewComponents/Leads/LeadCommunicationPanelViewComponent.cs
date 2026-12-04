using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.ViewComponents.Leads;

public sealed class LeadCommunicationPanelModel
{
    public required Lead Lead { get; init; }
    public string? WhatsAppLink { get; init; }
    public string? TelLink { get; init; }
    public bool HasEmail { get; init; }
    public bool SmtpConfigured { get; init; }
    public IReadOnlyList<LeadPickOption> Templates { get; init; } = Array.Empty<LeadPickOption>();
    public IReadOnlyList<LeadActivity> Recent { get; init; } = Array.Empty<LeadActivity>();
    public string ReturnUrl { get; init; } = string.Empty;
}

/// <summary>
/// LM4: communication panel of the lead detail page. Click-to-call and click-to-chat are plain links (nothing is logged by the click);
/// the user logs what happened, or sends an email from a template. Renders nothing when the lead is outside the viewer's scope.
/// <c>@await Component.InvokeAsync("LeadCommunicationPanel", new { leadId = Model.Id })</c>
/// </summary>
public sealed class LeadCommunicationPanelViewComponent : ViewComponent
{
    private static readonly LeadActivityType[] CommunicationTypes =
    {
        LeadActivityType.Call, LeadActivityType.Email, LeadActivityType.EmailInbound, LeadActivityType.WhatsAppManual,
        LeadActivityType.Meeting, LeadActivityType.SiteVisit
    };

    private readonly ILeadService _leads;
    private readonly ILeadCommunicationService _comm;
    private readonly ILeadCommLookupService _pick;
    private readonly ILeadActivityService _activity;
    private readonly IEmailService _email;
    private readonly ILocalizer _l;

    public LeadCommunicationPanelViewComponent(ILeadService leads, ILeadCommunicationService comm, ILeadCommLookupService pick,
        ILeadActivityService activity, IEmailService email, ILocalizer localizer)
    {
        _leads = leads;
        _comm = comm;
        _pick = pick;
        _activity = activity;
        _email = email;
        _l = localizer;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal);
        var lead = await _leads.GetAsync(leadId, scope, HttpContext.RequestAborted);
        if (lead == null || lead.AnonymizedAt != null) return Content(string.Empty);

        var hasEmail = LeadNormalizer.NormalizeEmail(lead.Email) != null;
        var model = new LeadCommunicationPanelModel
        {
            Lead = lead,
            WhatsAppLink = _comm.BuildWhatsAppLink(lead, _l.GetIn(lead.PreferredLanguage == "bn" ? "bn" : "en", "leads.comm.wa.prefill", lead.Name)),
            TelLink = _comm.BuildTelLink(lead),
            HasEmail = hasEmail,
            SmtpConfigured = hasEmail && await _email.IsSmtpConfiguredAsync(),
            Templates = hasEmail ? await _pick.GetEmailTemplatesAsync(HttpContext.RequestAborted) : Array.Empty<LeadPickOption>(),
            Recent = await _activity.ListAsync(leadId, scope, new LeadActivityFilter { Types = CommunicationTypes }, 5, null, HttpContext.RequestAborted),
            ReturnUrl = $"/Admin/Leads/Details/{leadId}#communication"
        };
        return View(model);
    }
}
