using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// Append-only timeline row. Never updated or deleted (SaveChanges throws) except by the anonymization service,
/// which sets ApplicationDbContext.AllowLeadActivityRewrite. Intentionally not a BaseEntity (no soft delete).
/// </summary>
public class LeadActivity
{
    public long Id { get; set; }
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    public LeadActivityType Type { get; set; }
    public LeadActivityDirection Direction { get; set; } = LeadActivityDirection.None;
    [StringLength(300)] public string? Title { get; set; }
    /// <summary>Free text (note, email body excerpt, call outcome). May hold personal data: scrubbed on anonymize.</summary>
    [StringLength(4000)] public string? Body { get; set; }
    /// <summary>Structured details (JSON), e.g. the duplicate submission fields, old/new values.</summary>
    public string? DataJson { get; set; }
    public int? FromStageId { get; set; }
    public int? ToStageId { get; set; }
    public int? DurationMinutes { get; set; }
    /// <summary>Email Message-ID for threading (outbound and IMAP-attached replies).</summary>
    [StringLength(300)] public string? MessageId { get; set; }
    [StringLength(450)] public string? ActorUserId { get; set; }
    [StringLength(200)] public string? ActorName { get; set; }
    /// <summary>True when written by the system / a background job / the public form (not a person).</summary>
    public bool IsSystem { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class LeadTask
{
    public int Id { get; set; }
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    [Required, StringLength(300)] public string Title { get; set; } = string.Empty;
    [StringLength(2000)] public string? Description { get; set; }
    public LeadTaskType Type { get; set; } = LeadTaskType.FollowUp;
    public LeadTaskPriority Priority { get; set; } = LeadTaskPriority.Normal;
    public LeadTaskStatus Status { get; set; } = LeadTaskStatus.Open;
    public DateTime DueAt { get; set; }
    /// <summary>Minutes before DueAt to send the reminder (0 = at due time, null = no reminder).</summary>
    public int? ReminderMinutesBefore { get; set; } = 0;
    public DateTime? ReminderSentAt { get; set; }
    public DateTime? OverdueNotifiedAt { get; set; }
    [Required, StringLength(450)] public string AssignedToUserId { get; set; } = string.Empty;
    [StringLength(450)] public string? CreatedByUserId { get; set; }
    public DateTime? CompletedAt { get; set; }
    [StringLength(450)] public string? CompletedByUserId { get; set; }
    [StringLength(1000)] public string? OutcomeNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public bool IsDeleted { get; set; }
}

public class LeadDocument
{
    public int Id { get; set; }
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    [Required, StringLength(200)] public string Title { get; set; } = string.Empty;
    [Required, StringLength(260)] public string FileName { get; set; } = string.Empty;
    /// <summary>Relative storage path under the private uploads root (never a public URL).</summary>
    [Required, StringLength(500)] public string StoragePath { get; set; } = string.Empty;
    [StringLength(100)] public string? ContentType { get; set; }
    public long SizeBytes { get; set; }
    [StringLength(450)] public string? UploadedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
}

/// <summary>Consent evidence captured on a public form: the exact text shown and when/where it was accepted.</summary>
public class LeadConsent
{
    public int Id { get; set; }
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    public LeadConsentPurpose Purpose { get; set; } = LeadConsentPurpose.Contact;
    /// <summary>Snapshot of the consent text shown (the language the person saw).</summary>
    [Required, StringLength(2000)] public string ConsentText { get; set; } = string.Empty;
    [StringLength(20)] public string? TextVersion { get; set; }
    [StringLength(5)] public string? Language { get; set; }
    [StringLength(100)] public string? FormKey { get; set; }
    [StringLength(45)] public string? IpAddress { get; set; }
    [StringLength(400)] public string? UserAgent { get; set; }
    public DateTime GivenAt { get; set; } = DateTime.UtcNow;
    public DateTime? WithdrawnAt { get; set; }
}

/// <summary>One row per submission that created or was merged into a lead (the full per-source trail).</summary>
public class LeadSourceHistory
{
    public int Id { get; set; }
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    public int SourceId { get; set; }
    public virtual LeadSource? Source { get; set; }
    [StringLength(100)] public string? FormKey { get; set; }
    public bool IsInitial { get; set; }
    public LeadInterestType InterestType { get; set; }
    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    public int? ServiceItemId { get; set; }
    [StringLength(200)] public string? UtmSource { get; set; }
    [StringLength(200)] public string? UtmMedium { get; set; }
    [StringLength(200)] public string? UtmCampaign { get; set; }
    [StringLength(1000)] public string? LandingPage { get; set; }
    [StringLength(1000)] public string? Referrer { get; set; }
    [StringLength(4000)] public string? Message { get; set; }
    /// <summary>The submitted contact values as typed (name, phone, email) so a merge never loses data. JSON.</summary>
    public string? SubmittedJson { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
}
