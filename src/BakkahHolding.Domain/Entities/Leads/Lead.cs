using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// One unified lead (prospect) replacing the scattered inquiry tables. Created or merged ONLY through
/// ILeadService.CreateOrMergeAsync. Open leads are unique per NormalizedPhone and per NormalizedEmail
/// (filtered unique indexes), so a duplicate submission can never create a second open lead.
/// </summary>
public class Lead : BaseEntity
{
    /// <summary>Human reference, e.g. LD-2026-000123. Unique.</summary>
    [Required, StringLength(32)] public string ReferenceNo { get; set; } = string.Empty;

    // ---- Contact (as typed by the person)
    [StringLength(200)] public string Name { get; set; } = string.Empty;
    [StringLength(40)] public string? Phone { get; set; }
    [StringLength(256)] public string? Email { get; set; }
    [StringLength(40)] public string? AlternatePhone { get; set; }
    /// <summary>"en" or "bn": language to use when replying.</summary>
    [StringLength(5)] public string PreferredLanguage { get; set; } = "en";

    // ---- Duplicate keys (LeadNormalizer). Null when the contact value is missing or invalid.
    /// <summary>Digits only, Bangladesh aware, canonical form 8801XXXXXXXXX (see LeadNormalizer.NormalizePhone).</summary>
    [StringLength(20)] public string? NormalizedPhone { get; set; }
    /// <summary>Trimmed lower-case email.</summary>
    [StringLength(256)] public string? NormalizedEmail { get; set; }

    // ---- Origin
    public int SourceId { get; set; }
    public virtual LeadSource? Source { get; set; }
    [StringLength(200)] public string? SourceDetail { get; set; }
    [StringLength(100)] public string? FormKey { get; set; }
    [StringLength(200)] public string? UtmSource { get; set; }
    [StringLength(200)] public string? UtmMedium { get; set; }
    [StringLength(200)] public string? UtmCampaign { get; set; }
    [StringLength(200)] public string? UtmTerm { get; set; }
    [StringLength(200)] public string? UtmContent { get; set; }
    /// <summary>Optional link to the existing marketing Campaign entity.</summary>
    public int? CampaignId { get; set; }
    [StringLength(1000)] public string? LandingPage { get; set; }
    [StringLength(1000)] public string? Referrer { get; set; }
    [StringLength(200)] public string? ReferredBy { get; set; }
    [StringLength(45)] public string? IpAddress { get; set; }
    [StringLength(400)] public string? UserAgent { get; set; }
    [StringLength(64)] public string? ImportBatchId { get; set; }

    // ---- Interest
    public LeadInterestType InterestType { get; set; } = LeadInterestType.Unknown;
    public int? PropertyId { get; set; }
    public virtual Property? Property { get; set; }
    public int? ProjectId { get; set; }
    public virtual Project? Project { get; set; }
    public int? ServiceItemId { get; set; }
    public virtual ServiceItem? ServiceItem { get; set; }
    public decimal? BudgetMin { get; set; }
    public decimal? BudgetMax { get; set; }
    [StringLength(200)] public string? PreferredArea { get; set; }
    public LeadTimeline Timeline { get; set; } = LeadTimeline.Unknown;
    /// <summary>First message / enquiry text (later submissions are kept in LeadSourceHistory and the timeline).</summary>
    [StringLength(4000)] public string? Message { get; set; }
    /// <summary>Expected deal value used by the forecast report. Optional.</summary>
    public decimal? ExpectedValue { get; set; }

    // ---- Ownership and pipeline
    [StringLength(450)] public string? OwnerUserId { get; set; }
    public int? TeamId { get; set; }
    public virtual LeadTeam? Team { get; set; }
    [StringLength(450)] public string? CreatedByUserId { get; set; }

    public int StageId { get; set; }
    public virtual LeadStage? Stage { get; set; }
    public DateTime StageEnteredAt { get; set; } = DateTime.UtcNow;
    /// <summary>Denormalized: Stage.Type != Open. Maintained by ILeadPipelineService; backs the open-lead unique indexes.</summary>
    public bool IsClosed { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? LostReasonId { get; set; }
    public virtual LeadLostReason? LostReason { get; set; }
    [StringLength(1000)] public string? LostNote { get; set; }

    public LeadTemperature Temperature { get; set; } = LeadTemperature.Cold;
    /// <summary>Effective score (0..100). When ScoreIsManual is true the scoring engine does not overwrite it.</summary>
    public int Score { get; set; }
    public bool ScoreIsManual { get; set; }

    // ---- Timers
    public DateTime? NextFollowUpAt { get; set; }
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;
    public DateTime? FirstResponseAt { get; set; }
    /// <summary>Deadline for the first human response; null when SLA is off (default).</summary>
    public DateTime? SlaDueAt { get; set; }
    public DateTime? SlaBreachedNotifiedAt { get; set; }
    public DateTime? SlaEscalatedAt { get; set; }
    public DateTime? StaleNotifiedAt { get; set; }

    // ---- Duplicates and history
    /// <summary>Number of duplicate submissions merged into this lead.</summary>
    public int DuplicateCount { get; set; }
    /// <summary>Set on the secondary lead of a manual merge. Merged leads are hidden from lists.</summary>
    public int? MergedIntoLeadId { get; set; }
    public virtual Lead? MergedIntoLead { get; set; }
    public DateTime? MergedAt { get; set; }
    /// <summary>A closed lead that came back after the reopen window creates a NEW lead linked to this previous one.</summary>
    public int? PreviousLeadId { get; set; }
    public virtual Lead? PreviousLead { get; set; }

    // ---- Conversion
    public int? ConvertedBookingId { get; set; }
    public int? ConvertedLeaseId { get; set; }
    public int? ConvertedServiceRequestId { get; set; }
    public DateTime? ConvertedAt { get; set; }

    /// <summary>Linked customer account (set on conversion or when the person registers with the same contact).</summary>
    [StringLength(450)] public string? UserId { get; set; }

    // ---- Privacy
    public bool ConsentGiven { get; set; }
    public DateTime? ConsentAt { get; set; }
    public DateTime? AnonymizedAt { get; set; }

    // ---- Legacy migration (idempotent: filtered unique indexes)
    public int? LegacyConsultId { get; set; }
    public int? LegacyContactId { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }

    public virtual ICollection<LeadTagMap> TagMaps { get; set; } = new List<LeadTagMap>();
}
