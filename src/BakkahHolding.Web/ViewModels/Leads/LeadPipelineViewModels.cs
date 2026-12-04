using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewModels.Leads;

// =================================================================================================
// LM2 Pipeline UI view models (lead list, board, detail, edit, admin lookups).
// =================================================================================================

public sealed record LeadOwnerOption(string UserId, string Name);

public sealed class LeadFilterOptions
{
    public IReadOnlyList<LeadStage> Stages { get; init; } = Array.Empty<LeadStage>();
    public IReadOnlyList<LeadSource> Sources { get; init; } = Array.Empty<LeadSource>();
    public IReadOnlyList<LeadTag> Tags { get; init; } = Array.Empty<LeadTag>();
    public IReadOnlyList<LeadLostReason> LostReasons { get; init; } = Array.Empty<LeadLostReason>();
    public IReadOnlyList<LeadOwnerOption> Owners { get; init; } = Array.Empty<LeadOwnerOption>();
    public IReadOnlyList<LeadTeam> Teams { get; init; } = Array.Empty<LeadTeam>();
    /// <summary>The viewer may see leads of other people (Team / All scope): the owner and team filters are shown.</summary>
    public bool CanSeeOthers { get; init; }
    public int StaleDays { get; init; }
    public int SlaMinutes { get; init; }
}

public sealed class LeadsIndexViewModel
{
    public required LeadSearchQuery Query { get; init; }
    public required PagedList<LeadListItem> Result { get; init; }
    public required LeadFilterOptions Options { get; init; }
    public IReadOnlyList<LeadSavedView> SavedViews { get; init; } = Array.Empty<LeadSavedView>();
    public int? ActiveViewId { get; init; }
    public LeadScopeLevel ScopeLevel { get; init; }
    /// <summary>Serialized current filter (sanitized, no paging): used by "save view" and "select all matching".</summary>
    public string FilterJson { get; init; } = "{}";
    public string CreatedFromText { get; init; } = string.Empty;
    public string CreatedToText { get; init; } = string.Empty;
    public int MaxBulk { get; init; }
}

public sealed class LeadBoardViewModel
{
    public required LeadSearchQuery Query { get; init; }
    public required LeadBoard Board { get; init; }
    public required LeadFilterOptions Options { get; init; }
    public int PerColumn { get; init; }
}

public sealed class LeadDetailsViewModel
{
    public required Lead Lead { get; init; }
    public string? OwnerName { get; init; }
    public string? CreatedByName { get; init; }
    public string? LinkedUserName { get; init; }
    public Lead? MergedInto { get; init; }
    public IReadOnlyList<LeadActivity> Activities { get; init; } = Array.Empty<LeadActivity>();
    public IReadOnlyList<LeadActivity> Notes { get; init; } = Array.Empty<LeadActivity>();
    public IReadOnlyList<LeadDocument> Documents { get; init; } = Array.Empty<LeadDocument>();
    public IReadOnlyList<LeadStage> Stages { get; init; } = Array.Empty<LeadStage>();
    /// <summary>Includes inactive and soft-deleted-safe fallbacks: stage id to stage (timeline names).</summary>
    public IReadOnlyDictionary<int, LeadStage> StageById { get; init; } = new Dictionary<int, LeadStage>();
    public IReadOnlyList<LeadLostReason> LostReasons { get; init; } = Array.Empty<LeadLostReason>();
    public IReadOnlyDictionary<int, LeadLostReason> LostReasonById { get; init; } = new Dictionary<int, LeadLostReason>();
    public IReadOnlyList<LeadTag> AllTags { get; init; } = Array.Empty<LeadTag>();
    public IReadOnlySet<int> TagIds { get; init; } = new HashSet<int>();
    public string ActivityFilter { get; init; } = "all";
    /// <summary>Id of the oldest shown activity when more exist (for "older" paging); null when this is the end.</summary>
    public long? OlderBeforeId { get; init; }
    public string? InterestLabel { get; init; }
}

public sealed class LeadEditViewModel
{
    public int Id { get; set; }
    public string? ReferenceNo { get; set; }

    [Required, StringLength(200)] public string Name { get; set; } = string.Empty;
    [StringLength(40)] public string? Phone { get; set; }
    [StringLength(256)] public string? Email { get; set; }
    [StringLength(40)] public string? AlternatePhone { get; set; }
    [StringLength(5)] public string? PreferredLanguage { get; set; } = "en";
    public int? SourceId { get; set; }
    [StringLength(200)] public string? SourceDetail { get; set; }
    public LeadInterestType InterestType { get; set; }
    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    public int? ServiceItemId { get; set; }
    public decimal? BudgetMin { get; set; }
    public decimal? BudgetMax { get; set; }
    [StringLength(200)] public string? PreferredArea { get; set; }
    public LeadTimeline Timeline { get; set; }
    public decimal? ExpectedValue { get; set; }
    /// <summary>Base64 of Lead.RowVersion (optimistic concurrency).</summary>
    public string? RowVersion { get; set; }

    // Not posted: page data.
    public IReadOnlyList<LeadSource> Sources { get; set; } = Array.Empty<LeadSource>();
    public IReadOnlyList<LeadLookupOption> Projects { get; set; } = Array.Empty<LeadLookupOption>();
    public IReadOnlyList<LeadLookupOption> Services { get; set; } = Array.Empty<LeadLookupOption>();
    public string? PropertyLabel { get; set; }
    public int? ConflictLeadId { get; set; }
}

public sealed record LeadLookupOption(int Id, string NameEn, string? NameBn);

public sealed class LeadBulkForm
{
    public List<int> LeadIds { get; set; } = new();
    public string BulkAction { get; set; } = string.Empty;
    public string? UserId { get; set; }
    public int? StageId { get; set; }
    public int? LostReasonId { get; set; }
    public int? TagId { get; set; }
    public LeadTemperature? Temperature { get; set; }
    public bool AllMatching { get; set; }
    public string? FilterJson { get; set; }
    public string? ReturnUrl { get; set; }
}

// ---- Admin lookups (stages / sources / lost reasons / tags) ----

public sealed class LeadStageForm
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public bool IsSystem { get; set; }
    [StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public LeadStageType Type { get; set; } = LeadStageType.Open;
    public string ColorToken { get; set; } = "neutral";
    public int WinProbability { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class LeadStagesIndexViewModel
{
    public IReadOnlyList<LeadStage> Stages { get; init; } = Array.Empty<LeadStage>();
}

public sealed class LeadSourceForm
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public bool IsSystem { get; set; }
    [StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public LeadSourceKind Kind { get; set; } = LeadSourceKind.Other;
    public bool IsActive { get; set; } = true;
}

public sealed class LeadLostReasonForm
{
    public int Id { get; set; }
    [StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class LeadTagForm
{
    public int Id { get; set; }
    [StringLength(60)] public string NameEn { get; set; } = string.Empty;
    [StringLength(60)] public string? NameBn { get; set; }
    public string ColorToken { get; set; } = "neutral";
    public bool IsActive { get; set; } = true;
}

public sealed class LeadSettingsHubViewModel
{
    public int BoardCardsPerColumn { get; init; }
}

/// <summary>Cards of one Kanban column (initial render and the "load more" JSON endpoint).</summary>
public sealed record LeadCardsModel(IReadOnlyList<LeadListItem> Items, IReadOnlyList<LeadStage> Stages, bool CanMove);
