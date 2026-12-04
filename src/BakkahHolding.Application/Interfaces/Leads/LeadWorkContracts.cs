using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// LEADS: tasks / SLA / notifications (LM3) and assignment / communication (LM4)
// =================================================================================================

public sealed class LeadTaskInput
{
    public required int LeadId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public LeadTaskType Type { get; init; } = LeadTaskType.FollowUp;
    public LeadTaskPriority Priority { get; init; } = LeadTaskPriority.Normal;
    public required DateTime DueAtUtc { get; init; }
    /// <summary>Null = no reminder, 0 = at due time.</summary>
    public int? ReminderMinutesBefore { get; init; } = 0;
    /// <summary>Null = the actor.</summary>
    public string? AssignedToUserId { get; init; }
}

public sealed class LeadTaskQuery
{
    public string? AssignedToUserId { get; set; }
    public int? LeadId { get; set; }
    public LeadTaskStatus? Status { get; set; }
    public bool? Overdue { get; set; }
    public DateTime? DueFromUtc { get; set; }
    public DateTime? DueToUtc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record LeadTaskItem(
    int Id, int LeadId, string LeadReferenceNo, string LeadName, string Title, string? Description,
    LeadTaskType Type, LeadTaskPriority Priority, LeadTaskStatus Status, DateTime DueAt, bool IsOverdue,
    string AssignedToUserId, string? AssignedToName, DateTime? CompletedAt);

/// <summary>"My day": overdue, due today and the next few days, for one user, scope-checked.</summary>
public sealed record LeadMyDay(
    IReadOnlyList<LeadTaskItem> Overdue, IReadOnlyList<LeadTaskItem> Today, IReadOnlyList<LeadTaskItem> Upcoming,
    int NewUnassignedOrUncontacted, int StaleLeads);

public interface ILeadTaskService
{
    Task<LeadResult> CreateAsync(LeadTaskInput input, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> UpdateAsync(int taskId, LeadTaskInput input, LeadScope scope, string actorUserId, CancellationToken ct = default);
    /// <summary>Marks Done, logs TaskCompleted, recomputes Lead.NextFollowUpAt. Only the assignee or someone who may edit the lead.</summary>
    Task<LeadResult> CompleteAsync(int taskId, string? outcomeNote, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> ReopenAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> CancelAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteAsync(int taskId, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadTask?> GetAsync(int taskId, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadTaskItem>> ListForLeadAsync(int leadId, LeadScope scope, CancellationToken ct = default);
    Task<PagedList<LeadTaskItem>> SearchAsync(LeadTaskQuery query, LeadScope scope, CancellationToken ct = default);
    Task<LeadMyDay> GetMyDayAsync(string userId, LeadScope scope, CancellationToken ct = default);
    /// <summary>Recomputes Lead.NextFollowUpAt = earliest open task due date (null when none).</summary>
    Task RecomputeNextFollowUpAsync(int leadId, CancellationToken ct = default);

    // Background job entry points (called by LM3 BackgroundServices under IDistributedJobLock). Return the number of items acted on.
    Task<int> ProcessRemindersAsync(DateTime nowUtc, CancellationToken ct = default);
    Task<int> ProcessOverdueAsync(DateTime nowUtc, CancellationToken ct = default);
}

/// <summary>First-response SLA and stale-lead monitoring (LM3). All thresholds come from ILeadSettingsService; 0 = off.</summary>
public interface ILeadSlaService
{
    /// <summary>SlaDueAt for a lead created at <paramref name="fromUtc"/>; null when SLA minutes = 0.</summary>
    Task<DateTime?> ComputeSlaDueAsync(DateTime fromUtc, CancellationToken ct = default);

    /// <summary>Open leads past SlaDueAt without FirstResponseAt: notify owner (SlaBreach), escalate after the escalation delay (SlaEscalation to manager). Idempotent via the *NotifiedAt columns.</summary>
    Task<int> ProcessSlaAsync(DateTime nowUtc, CancellationToken ct = default);

    /// <summary>Open leads with no activity for StaleDays: notify owner once (StaleLead) and write a StaleAlert activity.</summary>
    Task<int> ProcessStaleAsync(DateTime nowUtc, CancellationToken ct = default);
}

/// <summary>
/// In-app (UserNotification with ActionUrl to the lead) + email notifications (LM3 implements). Text comes from the localizer
/// (leads.notify.*) in the RECIPIENT's preferred language when known. Never throws to the caller (failures are logged).
/// </summary>
public interface ILeadNotificationService
{
    /// <summary>Recipients null = the lead's owner (or the managers with leads.view.all for UnassignedLead).</summary>
    Task NotifyAsync(LeadNotificationKind kind, int leadId, IReadOnlyCollection<string>? recipientUserIds = null, string? detail = null, CancellationToken ct = default);

    /// <summary>
    /// Like <see cref="NotifyAsync"/> but tells the caller whether delivery failed for a transient reason (false). "Nothing to do"
    /// (no active recipient, not even a manager) is NOT a failure. Jobs use it to release their "already notified" claim so the
    /// alert is retried instead of being lost.
    /// </summary>
    async Task<bool> TryNotifyAsync(LeadNotificationKind kind, int leadId, IReadOnlyCollection<string>? recipientUserIds = null, string? detail = null, CancellationToken ct = default)
    {
        await NotifyAsync(kind, leadId, recipientUserIds, detail, ct);
        return true;
    }
}

// -------------------------------------------------------------------------------------------------
// Assignment (LM4)
// -------------------------------------------------------------------------------------------------
public sealed record LeadAssignmentDecision(string? UserId, int? TeamId, int? RuleId, string Method);

public sealed record LeadAssignableUser(string UserId, string DisplayName, string? Email, IReadOnlyList<string> TeamNames, int OpenLeads);

public interface ILeadAssignmentService
{
    /// <summary>Manual assignment (needs leads.assign). Validates the assignee is an active staff user, logs Assigned, notifies, resets nothing else.</summary>
    Task<LeadResult> AssignAsync(int leadId, string? toUserId, int? teamId, string? reason, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>
    /// Decide an owner for a lead (does NOT save the lead): evaluates active rules by Priority, then the catch-all rule, then round-robin
    /// across default pool when LeadSettings.RoundRobinEnabled. Advances the round-robin cursor with optimistic concurrency.
    /// </summary>
    Task<LeadAssignmentDecision> ResolveAsync(Lead lead, CancellationToken ct = default);

    /// <summary>Apply ResolveAsync and save + log + notify (used for unassigned leads and "auto-assign" button).</summary>
    Task<LeadResult> AutoAssignAsync(int leadId, LeadScope scope, string? actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadAssignableUser>> GetAssignableUsersAsync(CancellationToken ct = default);

    // Rules
    Task<IReadOnlyList<LeadAssignmentRule>> GetRulesAsync(CancellationToken ct = default);
    Task<LeadAssignmentRule?> GetRuleAsync(int id, CancellationToken ct = default);
    /// <summary>Saves the rule and replaces its pool with <paramref name="poolUserIds"/> (ordered).</summary>
    Task<LeadResult> SaveRuleAsync(LeadAssignmentRule rule, IReadOnlyList<string> poolUserIds, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteRuleAsync(int id, string actorUserId, CancellationToken ct = default);

    // Teams
    Task<IReadOnlyList<LeadTeam>> GetTeamsAsync(CancellationToken ct = default);
    Task<LeadTeam?> GetTeamAsync(int id, CancellationToken ct = default);
    Task<LeadResult> SaveTeamAsync(LeadTeam team, IReadOnlyList<string> memberUserIds, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteTeamAsync(int id, string actorUserId, CancellationToken ct = default);
}

// -------------------------------------------------------------------------------------------------
// Communication (LM4)
// -------------------------------------------------------------------------------------------------
public sealed record LeadEmailRequest(int LeadId, string Subject, string BodyHtml, int? EmailTemplateId = null);

public interface ILeadCommunicationService
{
    /// <summary>Sends an email to the lead's address with a threaded Message-ID through IEmailService, logs an outbound Email activity (counts as first response). Needs leads.edit; scope-checked.</summary>
    Task<LeadResult> SendEmailAsync(LeadEmailRequest request, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Renders an email template (existing EmailTemplate entity) with lead placeholders ({{Name}}, {{Reference}}, {{Property}} ...) for preview. Output is HTML-encoded for values.</summary>
    Task<(string Subject, string BodyHtml)?> RenderTemplateAsync(int emailTemplateId, int leadId, LeadScope scope, CancellationToken ct = default);

    /// <summary>
    /// Manual click-to-chat / click-to-call helpers. These only build links; the user then logs what happened with ILeadActivityService.LogAsync.
    /// Returns null when the lead has no valid phone.
    /// </summary>
    string? BuildWhatsAppLink(Lead lead, string? prefilledText = null);
    string? BuildTelLink(Lead lead);

    /// <summary>Called by the IMAP inbox poller for each inbound message: attaches it to the lead matched by In-Reply-To/References (ContactThreading) or by sender email of an OPEN lead. Returns the lead id or null.</summary>
    Task<int?> AttachInboundEmailAsync(string fromEmail, string subject, string bodyText, string? messageId, IReadOnlyList<string> inReplyToOrReferences, DateTime receivedAtUtc, CancellationToken ct = default);
}
