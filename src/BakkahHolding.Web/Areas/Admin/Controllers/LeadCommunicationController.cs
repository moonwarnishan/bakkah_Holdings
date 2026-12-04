using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Posted shape of the "log communication" form (call, meeting, site visit, manual WhatsApp).</summary>
public class LeadLogForm
{
    public int LeadId { get; set; }
    /// <summary>call | meeting | visit | whatsapp</summary>
    public string? Channel { get; set; }
    /// <summary>out (default) | in</summary>
    public string? Direction { get; set; }
    public string? Outcome { get; set; }
    public int? DurationMinutes { get; set; }
    public string? Note { get; set; }
    public string? ReturnUrl { get; set; }
}

public class LeadEmailForm
{
    public int LeadId { get; set; }
    public int? TemplateId { get; set; }
    public string? Subject { get; set; }
    /// <summary>Plain text typed in the composer; converted to encoded HTML on the server.</summary>
    public string? Body { get; set; }
    public string? ReturnUrl { get; set; }
}

/// <summary>Communication actions of the lead detail page: log call / meeting / visit / WhatsApp, send email, preview a template.</summary>
[Area(AppConstants.Areas.Admin)]
public class LeadCommunicationController : Controller
{
    internal static readonly string[] Outcomes = { "connected", "noAnswer", "busy", "leftMessage", "wrongNumber", "interested", "notInterested", "callBack" };

    private readonly ILeadActivityService _activity;
    private readonly ILeadCommunicationService _comm;
    private readonly ILocalizer _l;

    public LeadCommunicationController(ILeadActivityService activity, ILeadCommunicationService comm, ILocalizer localizer)
    {
        _activity = activity;
        _comm = comm;
        _l = localizer;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Log(LeadLogForm form, CancellationToken ct)
    {
        var back = this.SafeReturnUrl(form.ReturnUrl, $"/Admin/Leads/Details/{form.LeadId}");

        var type = form.Channel switch
        {
            "call" => LeadActivityType.Call,
            "meeting" => LeadActivityType.Meeting,
            "visit" => LeadActivityType.SiteVisit,
            "whatsapp" => LeadActivityType.WhatsAppManual,
            _ => (LeadActivityType?)null
        };
        if (type == null)
        {
            TempData["Error"] = "leads.err.invalidActivityType";
            return Redirect(back);
        }

        var note = (form.Note ?? string.Empty).Trim();
        if (note.Length > 2000)
        {
            TempData["Error"] = "leads.comm.err.noteTooLong";
            return Redirect(back);
        }

        int? duration = null;
        if (type != LeadActivityType.WhatsAppManual && form.DurationMinutes.HasValue)
        {
            if (form.DurationMinutes < 0 || form.DurationMinutes > 1440)
            {
                TempData["Error"] = "leads.comm.err.durationRange";
                return Redirect(back);
            }
            duration = form.DurationMinutes;
        }

        var allowsOutcome = type is LeadActivityType.Call || type is LeadActivityType.WhatsAppManual;
        var outcome = allowsOutcome && form.Outcome != null && Outcomes.Contains(form.Outcome) ? form.Outcome : null;
        var direction = type is LeadActivityType.Meeting or LeadActivityType.SiteVisit
            ? LeadActivityDirection.None
            : (form.Direction == "in" ? LeadActivityDirection.Inbound : LeadActivityDirection.Outbound);

        var channelLabel = _l["leads.comm.channel." + form.Channel];
        var title = outcome == null ? channelLabel : $"{channelLabel} - {_l["leads.comm.outcome." + outcome]}";

        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _activity.LogAsync(new LeadActivityRequest
        {
            LeadId = form.LeadId,
            Type = type.Value,
            Direction = direction,
            Title = title,
            Body = note.Length == 0 ? null : note,
            DurationMinutes = duration,
            DataJson = JsonSerializer.Serialize(new { channel = form.Channel, outcome }),
            ActorUserId = this.CurrentUserId()
        }, scope, ct);

        if (result.Success) TempData["Success"] = "leads.comm.logged";
        else TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
        return Redirect(back);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> SendEmail(LeadEmailForm form, CancellationToken ct)
    {
        var back = this.SafeReturnUrl(form.ReturnUrl, $"/Admin/Leads/Details/{form.LeadId}");

        var body = form.Body ?? string.Empty;
        if (body.Length > 20000)
        {
            TempData["Error"] = "leads.comm.err.bodyTooLong";
            return Redirect(back);
        }

        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _comm.SendEmailAsync(
            new LeadEmailRequest(form.LeadId, form.Subject ?? string.Empty, LeadEmailHtml.FromPlainText(body), form.TemplateId),
            scope, this.CurrentUserId(), ct);

        if (result.Success) TempData["Success"] = "leads.comm.emailSent";
        else TempData["Error"] = result.ErrorKey ?? "leads.comm.err.sendFailed";
        return Redirect(back);
    }

    /// <summary>JSON: the template rendered for the lead (plain text for the composer). Never sends anything.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Preview(int leadId, int templateId, CancellationToken ct)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var rendered = await _comm.RenderTemplateAsync(templateId, leadId, scope, ct);
        if (rendered == null) return Json(new { ok = false, error = _l["leads.comm.err.templateNotFound"] });
        return Json(new { ok = true, subject = rendered.Value.Subject, body = LeadEmailHtml.ToPlainText(rendered.Value.BodyHtml) });
    }
}
