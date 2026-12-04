namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Typed Lead configuration (admin: Lead settings screen, permission leads.settings). Stored as Setting rows with group "leads"
/// (keys in LeadSettingKeys). Defaults are neutral: SLA, stale alerts and escalation are OFF (0). Everything is editable.
/// </summary>
public sealed class LeadSettingsModel
{
    /// <summary>First-response SLA in minutes from lead creation. 0 = off (default).</summary>
    public int SlaMinutes { get; set; }
    /// <summary>Extra minutes after an SLA breach before escalating to the team manager / EscalationUserId. 0 = no escalation (default).</summary>
    public int SlaEscalationMinutes { get; set; }
    /// <summary>Alert the owner when an open lead has had no activity for this many days. 0 = off (default).</summary>
    public int StaleDays { get; set; }
    /// <summary>Closed (Won/Lost) leads whose ClosedAt is older than this create a NEW linked lead instead of merging. Default 90.</summary>
    public int ReopenWindowDays { get; set; } = 90;
    /// <summary>When no assignment rule matches: rotate over all active staff that may own leads (leads.view.own + leads.edit). Default off.</summary>
    public bool RoundRobinEnabled { get; set; }
    public bool AutoAssignOnCreate { get; set; } = true;
    /// <summary>Notify managers (leads.view.all) when a lead is created without an owner.</summary>
    public bool NotifyManagersOnUnassigned { get; set; } = true;
    /// <summary>Email in addition to the in-app notification for reminders and alerts.</summary>
    public bool EmailNotificationsEnabled { get; set; } = true;
    /// <summary>Fallback escalation recipient when the lead has no team manager. Empty = none.</summary>
    public string? EscalationUserId { get; set; }

    public int WarmScoreThreshold { get; set; } = 30;
    public int HotScoreThreshold { get; set; } = 60;
    public int DuplicateScoreBump { get; set; } = 5;

    /// <summary>Public forms show the consent checkbox and refuse the post without it. Default on.</summary>
    public bool RequireConsent { get; set; } = true;
    public string ConsentTextEn { get; set; } = "I agree to be contacted about my enquiry and that my details are stored for this purpose.";
    public string ConsentTextBn { get; set; } = "আমি সম্মত যে আমার অনুসন্ধান সম্পর্কে আমার সাথে যোগাযোগ করা হবে এবং এই উদ্দেশ্যে আমার তথ্য সংরক্ষণ করা হবে।";
    /// <summary>Bump when the consent text changes (stored on every LeadConsent).</summary>
    public string ConsentVersion { get; set; } = "1";

    public int ImportMaxRows { get; set; } = 5000;
    public int BoardCardsPerColumn { get; set; } = 30;
}

public static class LeadSettingKeys
{
    public const string Group = "leads";
    public const string SlaMinutes = "leads.sla.minutes";
    public const string SlaEscalationMinutes = "leads.sla.escalationMinutes";
    public const string StaleDays = "leads.stale.days";
    public const string ReopenWindowDays = "leads.reopen.windowDays";
    public const string RoundRobinEnabled = "leads.assign.roundRobin";
    public const string AutoAssignOnCreate = "leads.assign.autoOnCreate";
    public const string NotifyManagersOnUnassigned = "leads.notify.managersOnUnassigned";
    public const string EmailNotificationsEnabled = "leads.notify.email";
    public const string EscalationUserId = "leads.sla.escalationUserId";
    public const string WarmScoreThreshold = "leads.score.warm";
    public const string HotScoreThreshold = "leads.score.hot";
    public const string DuplicateScoreBump = "leads.score.duplicateBump";
    public const string RequireConsent = "leads.consent.required";
    public const string ConsentTextEn = "leads.consent.text.en";
    public const string ConsentTextBn = "leads.consent.text.bn";
    public const string ConsentVersion = "leads.consent.version";
    public const string ImportMaxRows = "leads.import.maxRows";
    public const string BoardCardsPerColumn = "leads.board.cardsPerColumn";
}

public interface ILeadSettingsService
{
    /// <summary>Cached snapshot (cache dropped on save).</summary>
    Task<LeadSettingsModel> GetAsync(CancellationToken ct = default);

    /// <summary>Validates and clamps (negative to 0, thresholds ordered) then saves. Audited by the DbContext interceptor.</summary>
    Task SaveAsync(LeadSettingsModel model, string actorUserId, CancellationToken ct = default);

    void Invalidate();

    /// <summary>Insert missing default rows (seeding). Existing values are never overwritten.</summary>
    Task EnsureDefaultsAsync(CancellationToken ct = default);
}
