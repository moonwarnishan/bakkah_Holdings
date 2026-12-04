using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// Audit row for one AI call: who, which feature, provider/model, tokens, cost, status. Prompt and response text are
/// stored ONLY when the admin enabled "store prompts" in AI settings (and are then PII-masked when masking is on).
/// Append-only (SaveChanges throws on update/delete).
/// </summary>
public class AiRun
{
    public long Id { get; set; }
    [StringLength(450)] public string? UserId { get; set; }
    [StringLength(200)] public string? UserName { get; set; }
    public AiFeature Feature { get; set; }
    public AiProviderKind Provider { get; set; }
    [StringLength(150)] public string? Model { get; set; }
    public int? LeadId { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal EstimatedCost { get; set; }
    public AiRunStatus Status { get; set; }
    /// <summary>Short machine code or provider error class. Never the provider response body, never a key.</summary>
    [StringLength(100)] public string? ErrorCode { get; set; }
    public int DurationMs { get; set; }
    public bool PiiMasked { get; set; }
    public string? PromptText { get; set; }
    public string? ResponseText { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Monthly usage counter per provider. Period is "yyyyMM" (UTC). Used for the monthly usage/cost caps.</summary>
public class AiUsage
{
    public int Id { get; set; }
    [Required, StringLength(6)] public string Period { get; set; } = string.Empty;
    public AiProviderKind Provider { get; set; }
    public int Runs { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public decimal EstimatedCost { get; set; }
    public DateTime? UpdatedAt { get; set; }
    [Timestamp] public byte[]? RowVersion { get; set; }
}
