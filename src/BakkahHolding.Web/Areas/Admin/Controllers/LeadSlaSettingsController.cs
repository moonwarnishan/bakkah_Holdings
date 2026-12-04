using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.LeadTasks;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM3: SLA, escalation, stale-lead and notification settings. Loads the whole LeadSettingsModel and changes ONLY the fields
/// this screen owns (other modules own the rest). All values default to 0 / off.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadSlaSettingsController : Controller
{
    private readonly ILeadSettingsService _settings;
    private readonly ILeadAssignmentService _assignment;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public LeadSlaSettingsController(ILeadSettingsService settings, ILeadAssignmentService assignment, IAuditLogService audit, ILocalizer localizer)
    {
        _settings = settings;
        _assignment = assignment;
        _audit = audit;
        _l = localizer;
    }

    [HttpGet, HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        var m = await _settings.GetAsync(ct);
        return View(await BuildAsync(new LeadSlaSettingsForm
        {
            SlaMinutes = m.SlaMinutes,
            SlaEscalationMinutes = m.SlaEscalationMinutes,
            StaleDays = m.StaleDays,
            EmailNotificationsEnabled = m.EmailNotificationsEnabled,
            NotifyManagersOnUnassigned = m.NotifyManagersOnUnassigned,
            EscalationUserId = m.EscalationUserId
        }, ct));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Settings)]
    public async Task<IActionResult> Save(LeadSlaSettingsForm form, CancellationToken ct = default)
    {
        var users = await _assignment.GetAssignableUsersAsync(ct);
        var escalation = string.IsNullOrWhiteSpace(form.EscalationUserId) ? null : form.EscalationUserId.Trim();
        if (escalation != null && !users.Any(u => string.Equals(u.UserId, escalation, StringComparison.Ordinal)))
            ModelState.AddModelError(nameof(form.EscalationUserId), _l["leads.err.assigneeInvalid"]);

        if (!ModelState.IsValid)
        {
            return View("Index", await BuildAsync(form, ct));
        }

        var current = await _settings.GetAsync(ct);
        var before = (current.SlaMinutes, current.SlaEscalationMinutes, current.StaleDays);

        // Only the fields this screen owns.
        current.SlaMinutes = form.SlaMinutes;
        current.SlaEscalationMinutes = form.SlaEscalationMinutes;
        current.StaleDays = form.StaleDays;
        current.EmailNotificationsEnabled = form.EmailNotificationsEnabled;
        current.NotifyManagersOnUnassigned = form.NotifyManagersOnUnassigned;
        current.EscalationUserId = escalation;
        await _settings.SaveAsync(current, this.CurrentUserId(), ct);

        // Numbers and flags only: no user ids, names or contact details in the audit trail.
        await _audit.LogAsync("LeadSlaSettingsUpdated", "Setting", "leads.sla", "Lead SLA and alert settings updated", new
        {
            slaMinutesBefore = before.SlaMinutes,
            slaMinutes = current.SlaMinutes,
            escalationMinutesBefore = before.SlaEscalationMinutes,
            escalationMinutes = current.SlaEscalationMinutes,
            staleDaysBefore = before.StaleDays,
            staleDays = current.StaleDays,
            emailNotifications = current.EmailNotificationsEnabled,
            notifyManagersOnUnassigned = current.NotifyManagersOnUnassigned,
            escalationUserSet = current.EscalationUserId != null
        });

        TempData["Success"] = "shared.saved";
        return RedirectToAction(nameof(Index));
    }

    private async Task<LeadSlaSettingsViewModel> BuildAsync(LeadSlaSettingsForm form, CancellationToken ct)
    {
        var users = await _assignment.GetAssignableUsersAsync(ct);
        return new LeadSlaSettingsViewModel
        {
            Form = form,
            Users = users.Select(u => new LeadTaskUserOption(u.UserId, u.DisplayName)).OrderBy(u => u.DisplayName).ToList()
        };
    }
}
