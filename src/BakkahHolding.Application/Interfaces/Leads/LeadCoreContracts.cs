using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// LEADS: shared types and core contracts (FOUNDATION-OWNED, see C:\Moonwar\Bhakkah\docs\LEADS-ARCHITECTURE.md)
// Every method that returns or changes lead data takes a LeadScope (what the caller may see) so that visibility
// is enforced server-side in ONE place. Controllers get the scope from ILeadVisibility.GetScopeAsync(userId).
// =================================================================================================

public enum LeadScopeLevel { None = 0, Own = 1, Team = 2, All = 3 }

/// <summary>
/// What a user may see: Own = leads they own or created; Team = Own + leads owned by any member of a team they
/// belong to or manage + leads assigned to those teams; All = every lead. Resolved from permissions
/// (leads.view.own / team / all, hierarchical) by ILeadVisibility. SuperAdmin resolves to All.
/// </summary>
public sealed record LeadScope(
    LeadScopeLevel Level,
    string UserId,
    IReadOnlyCollection<string> TeamUserIds,
    IReadOnlyCollection<int> TeamIds)
{
    public static LeadScope None(string userId) => new(LeadScopeLevel.None, userId, Array.Empty<string>(), Array.Empty<int>());
    public static LeadScope Own(string userId) => new(LeadScopeLevel.Own, userId, Array.Empty<string>(), Array.Empty<int>());
    public static LeadScope All(string userId) => new(LeadScopeLevel.All, userId, Array.Empty<string>(), Array.Empty<int>());

    /// <summary>Scope for system code (background jobs, public capture, migrations). Never build this from user input.</summary>
    public static LeadScope System => new(LeadScopeLevel.All, "system", Array.Empty<string>(), Array.Empty<int>());
}

/// <summary>Standard operation result. ErrorKey is a localizer key (leads.err.*); controllers show L(ErrorKey).</summary>
public sealed record LeadResult(bool Success, string? ErrorKey = null, int? LeadId = null, int? ConflictLeadId = null)
{
    public static LeadResult Ok(int? leadId = null) => new(true, null, leadId);
    public static LeadResult Fail(string errorKey, int? conflictLeadId = null) => new(false, errorKey, null, conflictLeadId);
}

public enum LeadSubmitOutcome
{
    Created = 0,
    /// <summary>A closed lead older than the reopen window existed: a NEW lead was created with PreviousLeadId set.</summary>
    CreatedLinkedToPrevious = 1,
    /// <summary>Matched an open lead (by normalized phone OR email): merged, no second lead.</summary>
    MergedIntoOpen = 2,
    /// <summary>Matched a closed Won lead inside the window: merged as activity, stays Won.</summary>
    MergedIntoClosed = 3,
    /// <summary>Matched a closed Lost lead inside the window: merged and reopened into the default open stage.</summary>
    MergedAndReopened = 4,
    /// <summary>Not stored (no usable phone or email, spam, validation). ErrorKey says why.</summary>
    Rejected = 5
}

public sealed record LeadSubmitResult(LeadSubmitOutcome Outcome, int? LeadId, string? ReferenceNo, string? ErrorKey = null)
{
    public bool Success => Outcome != LeadSubmitOutcome.Rejected;
    public bool WasDuplicate => Outcome is LeadSubmitOutcome.MergedIntoOpen or LeadSubmitOutcome.MergedIntoClosed or LeadSubmitOutcome.MergedAndReopened;
    public static LeadSubmitResult Rejected(string errorKey) => new(LeadSubmitOutcome.Rejected, null, null, errorKey);
}

/// <summary>
/// Everything a capture point knows. SourceCode is a LeadSourceCodes constant (or an admin-defined source code).
/// At least one of Phone / Email must normalize to a valid key, otherwise the submission is Rejected.
/// Public forms MUST NOT tell the visitor whether it was a duplicate (show the same thank-you).
/// </summary>
public sealed class LeadSubmission
{
    public string? Name { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? Message { get; init; }
    public required string SourceCode { get; init; }
    public string? SourceDetail { get; init; }
    /// <summary>Which form: "property-inquiry", "project-inquiry", "contact", "service-request", "booking-start", "newsletter", "quick-add", "csv-import" ...</summary>
    public string? FormKey { get; init; }
    public LeadInterestType InterestType { get; init; } = LeadInterestType.Unknown;
    public int? PropertyId { get; init; }
    public int? ProjectId { get; init; }
    public int? ServiceItemId { get; init; }
    public decimal? BudgetMin { get; init; }
    public decimal? BudgetMax { get; init; }
    public string? PreferredArea { get; init; }
    public LeadTimeline Timeline { get; init; } = LeadTimeline.Unknown;
    public string? PreferredLanguage { get; init; }
    public string? UtmSource { get; init; }
    public string? UtmMedium { get; init; }
    public string? UtmCampaign { get; init; }
    public string? UtmTerm { get; init; }
    public string? UtmContent { get; init; }
    public int? CampaignId { get; init; }
    public string? LandingPage { get; init; }
    public string? Referrer { get; init; }
    public string? ReferredBy { get; init; }
    public string? IpAddress { get; init; }
    public string? UserAgent { get; init; }
    /// <summary>Signed-in customer who submitted (links the lead to the account).</summary>
    public string? UserId { get; init; }
    /// <summary>Staff member who typed it (quick-add / import). Null for public forms.</summary>
    public string? ActorUserId { get; init; }
    public bool ConsentGiven { get; init; }
    public string? ConsentText { get; init; }
    public string? ConsentTextVersion { get; init; }
    public bool MarketingConsent { get; init; }
    public string? ImportBatchId { get; init; }
    public int? LegacyConsultId { get; init; }
    public int? LegacyContactId { get; init; }
    /// <summary>Original time (legacy migration / import). Null = now.</summary>
    public DateTime? SubmittedAtUtc { get; init; }
    /// <summary>Skip owner/assignee notifications (bulk import and migration).</summary>
    public bool SuppressNotifications { get; init; }
    /// <summary>Skip auto assignment (migration keeps history unassigned unless OwnerUserId is set).</summary>
    public bool SkipAutoAssign { get; init; }

    /// <summary>History import only: a row without a usable phone / email still becomes a lead (with no duplicate keys) instead of being lost.</summary>
    public bool AllowNoContact { get; init; }
    public string? OwnerUserId { get; init; }
}

/// <summary>Editable lead fields (edit form). Null Phone/Email clears the value; the duplicate key is re-checked.</summary>
public sealed class LeadUpdate
{
    public required string Name { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? AlternatePhone { get; init; }
    public string? PreferredLanguage { get; init; }
    public int? SourceId { get; init; }
    public string? SourceDetail { get; init; }
    public LeadInterestType InterestType { get; init; }
    public int? PropertyId { get; init; }
    public int? ProjectId { get; init; }
    public int? ServiceItemId { get; init; }
    public decimal? BudgetMin { get; init; }
    public decimal? BudgetMax { get; init; }
    public string? PreferredArea { get; init; }
    public LeadTimeline Timeline { get; init; }
    public decimal? ExpectedValue { get; init; }
    /// <summary>Concurrency token from the form (Lead.RowVersion). Null = do not check.</summary>
    public byte[]? RowVersion { get; init; }
}

public sealed class LeadSearchQuery
{
    public string? Q { get; set; }
    public List<int>? StageIds { get; set; }
    public LeadStageType? StageType { get; set; }
    public List<int>? SourceIds { get; set; }
    public string? OwnerUserId { get; set; }
    public bool? Unassigned { get; set; }
    public bool? Mine { get; set; }
    public int? TeamId { get; set; }
    public List<int>? TagIds { get; set; }
    public LeadTemperature? Temperature { get; set; }
    public int? MinScore { get; set; }
    public DateTime? CreatedFromUtc { get; set; }
    public DateTime? CreatedToUtc { get; set; }
    public bool? FollowUpOverdue { get; set; }
    public bool? FollowUpToday { get; set; }
    public bool? Stale { get; set; }
    public bool? SlaBreached { get; set; }
    public bool? HasOpenTask { get; set; }
    public LeadInterestType? InterestType { get; set; }
    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    public int? ServiceItemId { get; set; }
    public string? Campaign { get; set; }
    /// <summary>Include merged-away leads (admin merge screens only). Default false.</summary>
    public bool IncludeMerged { get; set; }
    /// <summary>created, updated, activity, followup, score, name, stage. Default: activity.</summary>
    public string? SortBy { get; set; }
    public bool Desc { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record LeadTagInfo(int Id, string NameEn, string? NameBn, string ColorToken);

/// <summary>Row of the lead list and of a Kanban card. Names are both languages; the view picks with @Pick.</summary>
public sealed record LeadListItem(
    int Id, string ReferenceNo, string Name, string? Phone, string? Email,
    int StageId, string StageNameEn, string? StageNameBn, LeadStageType StageType, string StageColorToken,
    int SourceId, string SourceNameEn, string? SourceNameBn,
    string? OwnerUserId, string? OwnerName,
    int Score, LeadTemperature Temperature, LeadInterestType InterestType,
    int? PropertyId, int? ProjectId, int? ServiceItemId, string? InterestLabel,
    DateTime CreatedAt, DateTime LastActivityAt, DateTime? NextFollowUpAt, DateTime? SlaDueAt, DateTime? FirstResponseAt,
    int DuplicateCount, bool IsClosed, IReadOnlyList<LeadTagInfo> Tags);

/// <summary>Result of the automatic duplicate check.</summary>
public sealed record LeadDuplicateMatch(Lead Lead, bool MatchedByPhone, bool MatchedByEmail, bool IsClosed, bool InsideReopenWindow);

/// <summary>A possible duplicate shown on the lead page / merge screen.</summary>
public sealed record LeadDuplicateCandidate(int LeadId, string ReferenceNo, string Name, string? Phone, string? Email, bool SamePhone, bool SameEmail, bool IsClosed, string StageNameEn, string? StageNameBn);

public enum LeadBulkAction { Assign = 0, ChangeStage = 1, AddTag = 2, RemoveTag = 3, Delete = 4, SetTemperature = 5 }

public sealed record LeadBulkRequest(
    IReadOnlyList<int> LeadIds, LeadBulkAction Action,
    string? UserId = null, int? StageId = null, int? LostReasonId = null, int? TagId = null, LeadTemperature? Temperature = null);

public sealed record LeadBulkResult(int Succeeded, int Skipped, IReadOnlyList<string> ErrorKeys);

public sealed record LeadBoardColumn(LeadStage Stage, IReadOnlyList<LeadListItem> Items, int Total);

public sealed record LeadBoard(IReadOnlyList<LeadBoardColumn> Columns);

public sealed class LeadActivityRequest
{
    public required int LeadId { get; init; }
    public required LeadActivityType Type { get; init; }
    public LeadActivityDirection Direction { get; init; } = LeadActivityDirection.None;
    public string? Title { get; init; }
    public string? Body { get; init; }
    public string? DataJson { get; init; }
    public int? FromStageId { get; init; }
    public int? ToStageId { get; init; }
    public int? DurationMinutes { get; init; }
    public string? MessageId { get; init; }
    public string? ActorUserId { get; init; }
    public string? ActorName { get; init; }
    public bool IsSystem { get; init; }
    public DateTime? OccurredAtUtc { get; init; }
}

public sealed class LeadActivityFilter
{
    public IReadOnlyList<LeadActivityType>? Types { get; set; }
    public bool HideSystem { get; set; }
}

// -------------------------------------------------------------------------------------------------
// ILeadService (LM1 implements)
// -------------------------------------------------------------------------------------------------
public interface ILeadService
{
    /// <summary>
    /// THE only way a lead is created. Normalizes phone/email, looks for a matching OPEN lead (phone OR email) and merges into it
    /// (activity DuplicateMerged with the new details, source history row, interest update, score bump via ILeadScoringService,
    /// owner notification via ILeadNotificationService) or creates a lead (default stage, auto-assign via ILeadAssignmentService,
    /// SLA due, consent record, source history, Created activity, scoring). Closed leads: inside the reopen window merge
    /// (Lost is reopened); older than the window create a new lead with PreviousLeadId. Runs in an execution-strategy
    /// transaction; a unique-index violation (race) is retried once as a merge. Never throws for business rejections.
    /// </summary>
    Task<LeadSubmitResult> CreateOrMergeAsync(LeadSubmission submission, CancellationToken ct = default);

    /// <summary>Lead with Stage, Source, LostReason, Team, TagMaps.Tag, Property, Project, ServiceItem loaded; null when missing OR outside the scope (no IDOR).</summary>
    Task<Lead?> GetAsync(int id, LeadScope scope, CancellationToken ct = default);

    Task<PagedList<LeadListItem>> SearchAsync(LeadSearchQuery query, LeadScope scope, CancellationToken ct = default);

    /// <summary>Ids matching the filter inside the scope (for "select all matching" bulk actions and export). Capped at <paramref name="max"/>.</summary>
    Task<IReadOnlyList<int>> SearchIdsAsync(LeadSearchQuery query, LeadScope scope, int max, CancellationToken ct = default);

    /// <summary>Edits fields (needs leads.edit at the controller). Changing phone/email onto another open lead fails with ConflictLeadId (offer merge).</summary>
    Task<LeadResult> UpdateAsync(int id, LeadUpdate update, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Soft delete (needs leads.delete).</summary>
    Task<LeadResult> DeleteAsync(int id, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Privacy: clears name/phone/email/message, keys, timeline text and documents; keeps counts for reports (needs leads.privacy).</summary>
    Task<LeadResult> AnonymizeAsync(int id, LeadScope scope, string actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadSourceHistory>> GetSourceHistoryAsync(int leadId, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadConsent>> GetConsentsAsync(int leadId, LeadScope scope, CancellationToken ct = default);
}

/// <summary>Idempotent migration of historical Consults and Contacts into leads (LM1). Safe to run on every start.</summary>
public interface ILeadLegacyMigrator
{
    Task<LeadLegacyMigrationResult> MigrateAsync(CancellationToken ct = default);
}

public sealed record LeadLegacyMigrationResult(int ConsultsImported, int ContactsImported, int MergedIntoExisting, int Skipped);

// -------------------------------------------------------------------------------------------------
// ILeadVisibility (LM4 implements; LeadScopeFilter in Application does the query part)
// -------------------------------------------------------------------------------------------------
public interface ILeadVisibility
{
    /// <summary>Resolve the widest scope the user's permissions grant: all, else team, else own, else None. SuperAdmin = All.</summary>
    Task<LeadScope> GetScopeAsync(string userId, CancellationToken ct = default);

    /// <summary>Narrow an IQueryable of leads to the scope. EVERY lead query (list, board, export, reports, AI, tasks) must go through this or LeadScopeFilter.Apply.</summary>
    IQueryable<Lead> Apply(IQueryable<Lead> query, LeadScope scope);

    bool CanAccess(Lead lead, LeadScope scope);
    Task<bool> CanAccessAsync(int leadId, LeadScope scope, CancellationToken ct = default);
}

// -------------------------------------------------------------------------------------------------
// ILeadDuplicateService (LM1 implements)
// -------------------------------------------------------------------------------------------------
public interface ILeadDuplicateService
{
    /// <summary>Finds the existing lead for these normalized keys: open lead first (phone then email), else the newest closed lead; reports reopen-window state. Excludes <paramref name="excludeLeadId"/>.</summary>
    Task<LeadDuplicateMatch?> FindMatchAsync(string? normalizedPhone, string? normalizedEmail, int? excludeLeadId = null, CancellationToken ct = default);

    /// <summary>Possible duplicates of a lead for the admin merge screen (scoped).</summary>
    Task<IReadOnlyList<LeadDuplicateCandidate>> FindCandidatesAsync(int leadId, LeadScope scope, CancellationToken ct = default);

    /// <summary>Manual merge (needs leads.merge): secondary becomes MergedIntoLeadId=primary; timeline, tasks, tags, documents, source history move to the primary. Reversible via Unmerge.</summary>
    Task<LeadResult> MergeAsync(int primaryLeadId, int secondaryLeadId, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Restores the secondary lead of a manual merge (fails with leads.err.unmergeConflict when its contact now belongs to another open lead).</summary>
    Task<LeadResult> UnmergeAsync(int secondaryLeadId, LeadScope scope, string actorUserId, CancellationToken ct = default);
}

// -------------------------------------------------------------------------------------------------
// ILeadLookupService (LM2 implements): stages, sources, lost reasons, tags (admin CRUD + cached reads)
// -------------------------------------------------------------------------------------------------
public interface ILeadLookupService
{
    Task<IReadOnlyList<LeadStage>> GetStagesAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<LeadStage?> GetStageAsync(int id, CancellationToken ct = default);
    Task<LeadStage?> GetDefaultStageAsync(CancellationToken ct = default);
    Task<LeadResult> SaveStageAsync(LeadStage stage, string actorUserId, CancellationToken ct = default);
    /// <summary>Moves leads of the stage to <paramref name="reassignToStageId"/> then soft-deletes it. System stages cannot be deleted.</summary>
    Task<LeadResult> DeleteStageAsync(int id, int reassignToStageId, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> ReorderStagesAsync(IReadOnlyList<int> orderedStageIds, string actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadSource>> GetSourcesAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<LeadSource?> GetSourceByCodeAsync(string code, CancellationToken ct = default);
    Task<LeadResult> SaveSourceAsync(LeadSource source, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteSourceAsync(int id, string actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadLostReason>> GetLostReasonsAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<LeadResult> SaveLostReasonAsync(LeadLostReason reason, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteLostReasonAsync(int id, string actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadTag>> GetTagsAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<LeadResult> SaveTagAsync(LeadTag tag, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteTagAsync(int id, string actorUserId, CancellationToken ct = default);
}

// -------------------------------------------------------------------------------------------------
// ILeadPipelineService (LM2 implements)
// -------------------------------------------------------------------------------------------------
public interface ILeadPipelineService
{
    /// <summary>Moves a lead. Lost requires lostReasonId (leads.err.lostReasonRequired). Sets IsClosed/ClosedAt/StageEnteredAt, writes StageChanged, calls scoring, notifies on Won.</summary>
    Task<LeadResult> MoveToStageAsync(int leadId, int stageId, int? lostReasonId, string? note, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Reopens a closed lead into <paramref name="stageId"/> (default open stage when null). Fails when its contact now belongs to another open lead.</summary>
    Task<LeadResult> ReopenAsync(int leadId, int? stageId, LeadScope scope, string actorUserId, CancellationToken ct = default);

    Task<LeadResult> SetTagsAsync(int leadId, IReadOnlyCollection<int> tagIds, LeadScope scope, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> SetTemperatureAsync(int leadId, LeadTemperature temperature, LeadScope scope, string actorUserId, CancellationToken ct = default);

    Task<LeadBulkResult> BulkAsync(LeadBulkRequest request, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Kanban data: one column per active stage with up to <paramref name="perColumn"/> cards and the true total.</summary>
    Task<LeadBoard> GetBoardAsync(LeadSearchQuery filter, LeadScope scope, int perColumn = 30, CancellationToken ct = default);

    // Saved views (per user; shared views visible to all list users)
    Task<IReadOnlyList<LeadSavedView>> GetSavedViewsAsync(string userId, CancellationToken ct = default);
    Task<LeadResult> SaveViewAsync(LeadSavedView view, string userId, CancellationToken ct = default);
    Task<LeadResult> DeleteViewAsync(int viewId, string userId, CancellationToken ct = default);
}

// -------------------------------------------------------------------------------------------------
// ILeadActivityService (FOUNDATION implements: Infrastructure/Services/Leads/LeadActivityService.cs)
// -------------------------------------------------------------------------------------------------
public interface ILeadActivityService
{
    /// <summary>
    /// Appends a timeline row and updates the lead: LastActivityAt always; FirstResponseAt (once) when a PERSON logs a Call,
    /// outbound Email, WhatsAppManual, Meeting or SiteVisit. No scope check (callers already checked). When
    /// <paramref name="saveChanges"/> is false the row is only added to the context (caller saves).
    /// </summary>
    Task<LeadActivity> AddAsync(LeadActivityRequest request, bool saveChanges = true, CancellationToken ct = default);

    /// <summary>Scope-checked manual logging from the UI (call, meeting, visit, WhatsApp-manual, note). Needs leads.edit at the controller.</summary>
    Task<LeadResult> LogAsync(LeadActivityRequest request, LeadScope scope, CancellationToken ct = default);

    /// <summary>Newest first. Empty when the lead is outside the scope.</summary>
    Task<IReadOnlyList<LeadActivity>> ListAsync(int leadId, LeadScope scope, LeadActivityFilter? filter = null, int take = 50, long? beforeId = null, CancellationToken ct = default);
}
