using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Services.Ai;

namespace BakkahHolding.Web.ViewModels.Ai;

/// <summary>One provider block of the settings form. NewApiKey is write-only: it is never rendered back (always posted blank).</summary>
public sealed class AiProviderForm
{
    public AiProviderKind Kind { get; set; }
    [StringLength(150)] public string? Model { get; set; }
    [StringLength(500)] public string? BaseUrl { get; set; }
    [StringLength(40)] public string? ApiVersion { get; set; }
    [StringLength(150)] public string? Deployment { get; set; }
    [StringLength(600)] public string? NewApiKey { get; set; }
    public bool ClearKey { get; set; }
}

public sealed class AiFeatureForm
{
    public AiFeature Feature { get; set; }
    public bool Enabled { get; set; }
}

public sealed class AiSettingsForm
{
    public bool Enabled { get; set; }
    public AiProviderKind ActiveProvider { get; set; } = AiProviderKind.Anthropic;
    /// <summary>Numbers are posted as text and parsed with the invariant culture (the page may be in Bangla).</summary>
    [StringLength(10)] public string? Temperature { get; set; } = "0.3";
    public int MaxTokens { get; set; } = 800;
    public int TimeoutSeconds { get; set; } = 30;
    public bool MaskPii { get; set; } = true;
    public bool StorePrompts { get; set; }
    public int MonthlyRunCap { get; set; }
    public long MonthlyTokenCap { get; set; }
    [StringLength(20)] public string? MonthlyCostCap { get; set; } = "0";
    [StringLength(20)] public string? InputCostPerMillionTokens { get; set; } = "0";
    [StringLength(20)] public string? OutputCostPerMillionTokens { get; set; } = "0";
    public List<AiProviderForm> Providers { get; set; } = new();
    public List<AiFeatureForm> Features { get; set; } = new();
}

/// <summary>Everything the settings page shows. HasKey says "a key is saved" and nothing else about it.</summary>
public sealed class AiSettingsPage
{
    public required AiSettingsForm Form { get; init; }
    public required IReadOnlyDictionary<AiProviderKind, bool> HasKey { get; init; }
    public required AiUsageSummary Usage { get; init; }
    public bool Ready { get; init; }
}

public sealed class AiRunsFilter
{
    public AiFeature? Feature { get; set; }
    public AiRunStatus? Status { get; set; }
    public AiProviderKind? Provider { get; set; }
    public string? User { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public int Page { get; set; } = 1;
}

public sealed class AiRunsPage
{
    public required AiRunsFilter Filter { get; init; }
    public required AiRunPage Result { get; init; }
}

/// <summary>Model of the lead AI panel view component.</summary>
public sealed class LeadAiPanelModel
{
    public int LeadId { get; init; }
    public string LeadReference { get; init; } = string.Empty;
    /// <summary>"en" or "bn": preselected reply language (the lead's preferred language).</summary>
    public string ReplyLanguage { get; init; } = "en";
    public bool CanSummary { get; init; }
    public bool CanReply { get; init; }
    public bool CanNextAction { get; init; }
    public bool CanScore { get; init; }
    public bool CanTranslate { get; init; }
    /// <summary>The user may apply a score (leads.edit): the "apply" button posts to LeadScore/SetManual.</summary>
    public bool CanApplyScore { get; init; }
}
