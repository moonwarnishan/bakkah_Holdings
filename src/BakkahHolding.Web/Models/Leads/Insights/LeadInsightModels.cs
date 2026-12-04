using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Routing;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;

namespace BakkahHolding.Web.Models.Leads.Insights;

// =================================================================================================
// LM5 view models: reports, SVG chart models, scoring rule form, conversion forms
// =================================================================================================

/// <summary>Report filter bound from the query string (dates are business-local calendar dates).</summary>
public sealed class LeadReportFilterInput
{
    [DataType(DataType.Date)] public DateTime? From { get; set; }
    [DataType(DataType.Date)] public DateTime? To { get; set; }
    public int? SourceId { get; set; }
    [StringLength(450)] public string? OwnerUserId { get; set; }
    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    [StringLength(200)] public string? Campaign { get; set; }
    public int? TeamId { get; set; }

    /// <summary>Swaps reversed dates and trims text so a hand-edited URL cannot produce an empty or odd range.</summary>
    public void Normalize()
    {
        if (From.HasValue && To.HasValue && To.Value.Date < From.Value.Date) (From, To) = (To, From);
        Campaign = string.IsNullOrWhiteSpace(Campaign) ? null : Campaign.Trim();
        OwnerUserId = string.IsNullOrWhiteSpace(OwnerUserId) ? null : OwnerUserId.Trim();
    }

    public LeadReportFilter ToFilter() => new(
        FromUtc: From.HasValue ? DisplayTime.LocalDateToUtc(From.Value) : null,
        ToUtc: To.HasValue ? DisplayTime.LocalDateToUtc(To.Value.Date.AddDays(1)) : null,
        SourceId: SourceId, OwnerUserId: OwnerUserId, PropertyId: PropertyId, ProjectId: ProjectId, Campaign: Campaign, TeamId: TeamId);

    /// <summary>Route values that carry the filter over to the other report tabs.</summary>
    public RouteValueDictionary ToRoute(string? dimension = null)
    {
        var rv = new RouteValueDictionary();
        if (From.HasValue) rv["From"] = From.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (To.HasValue) rv["To"] = To.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (SourceId.HasValue) rv["SourceId"] = SourceId.Value;
        if (!string.IsNullOrEmpty(OwnerUserId)) rv["OwnerUserId"] = OwnerUserId;
        if (PropertyId.HasValue) rv["PropertyId"] = PropertyId.Value;
        if (ProjectId.HasValue) rv["ProjectId"] = ProjectId.Value;
        if (!string.IsNullOrEmpty(Campaign)) rv["Campaign"] = Campaign;
        if (TeamId.HasValue) rv["TeamId"] = TeamId.Value;
        if (dimension != null) rv["dimension"] = dimension;
        return rv;
    }
}

public class LeadReportPageModel
{
    public LeadReportFilterInput Filter { get; set; } = new();
    public LeadReportFilterOptions Options { get; set; } = new(
        Array.Empty<LeadFilterOption>(), Array.Empty<LeadFilterOption>(), Array.Empty<LeadFilterOption>(),
        Array.Empty<LeadFilterOption>(), Array.Empty<LeadFilterOption>(), Array.Empty<LeadFilterOption>());
    /// <summary>overview, conversion, response, lost, aging, forecast.</summary>
    public string Tab { get; set; } = "overview";
    public string? Dimension { get; set; }
    public LeadScopeLevel ScopeLevel { get; set; }
}

public sealed class LeadReportOverviewModel : LeadReportPageModel
{
    public LeadKpiSummary Kpis { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    public IReadOnlyList<LeadFunnelRow> Funnel { get; set; } = Array.Empty<LeadFunnelRow>();
}

public sealed class LeadReportConversionModel : LeadReportPageModel
{
    public LeadReportDimension DimensionKind { get; set; }
    public IReadOnlyList<LeadConversionRow> Rows { get; set; } = Array.Empty<LeadConversionRow>();
}

public sealed class LeadReportResponseModel : LeadReportPageModel
{
    public LeadResponseTimeSummary Summary { get; set; } = new(0, 0, 0, 0, 0, 0, Array.Empty<LeadConversionRow>());
}

public sealed class LeadReportLostModel : LeadReportPageModel
{
    public IReadOnlyList<LeadLostReasonRow> Rows { get; set; } = Array.Empty<LeadLostReasonRow>();
}

public sealed class LeadReportAgingModel : LeadReportPageModel
{
    public IReadOnlyList<LeadAgingBucket> Buckets { get; set; } = Array.Empty<LeadAgingBucket>();
}

public sealed class LeadReportForecastModel : LeadReportPageModel
{
    public IReadOnlyList<LeadForecastRow> Rows { get; set; } = Array.Empty<LeadForecastRow>();
}

// ---- charts (rendered by Views/Shared/Leads/_*Chart.cshtml as inline SVG) ----

public static class LeadChartTones
{
    private static readonly HashSet<string> Allowed = new() { "neutral", "info", "primary", "success", "warning", "danger" };
    private static readonly string[] Cycle = { "primary", "info", "success", "warning", "danger", "neutral" };

    /// <summary>Only design-token names ever reach a CSS class.</summary>
    public static string Safe(string? tone) => tone != null && Allowed.Contains(tone) ? tone : "neutral";

    public static string ByIndex(int i) => Cycle[Math.Abs(i) % Cycle.Length];
}

public sealed record LeadChartItem(string Label, decimal Value, string ValueText, string Tone, decimal? Overlay = null, string OverlayTone = "success");

public sealed record LeadBarChartModel(string Title, IReadOnlyList<LeadChartItem> Items);

public sealed record LeadFunnelChartItem(string Label, int Reached, string ValueText, string Tone);

public sealed record LeadFunnelChartModel(string Title, IReadOnlyList<LeadFunnelChartItem> Items);

public sealed record LeadDonutSlice(string Label, decimal Value, string ValueText, string Tone);

public sealed record LeadDonutChartModel(string Title, string CenterText, IReadOnlyList<LeadDonutSlice> Slices);

// ---- scoring rules ----

public sealed class LeadScoreRuleForm
{
    public int Id { get; set; }
    [Required, StringLength(150)] public string NameEn { get; set; } = string.Empty;
    [StringLength(150)] public string? NameBn { get; set; }
    public LeadScoreCondition Condition { get; set; } = LeadScoreCondition.SourceIs;
    [Range(-100, 100)] public int Points { get; set; } = 10;
    [Range(1, 100)] public int MaxApplications { get; set; } = 1;
    [Range(0, 100000)] public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    // One input per kind of parameter; the one matching Condition is used on the server (the page script only shows the right one).
    [StringLength(40)] public string? ParamSource { get; set; }
    [StringLength(40)] public string? ParamInterest { get; set; }
    [StringLength(40)] public string? ParamTimeline { get; set; }
    [StringLength(30)] public string? ParamBudget { get; set; }
    [StringLength(200)] public string? ParamKeywords { get; set; }
    [StringLength(40)] public string? ParamStage { get; set; }
    [StringLength(20)] public string? ParamTag { get; set; }

    public string? ParamFor(LeadScoreCondition c) => c switch
    {
        LeadScoreCondition.SourceIs => ParamSource,
        LeadScoreCondition.InterestTypeIs => ParamInterest,
        LeadScoreCondition.TimelineIs => ParamTimeline,
        LeadScoreCondition.BudgetAtLeast => ParamBudget,
        LeadScoreCondition.MessageContains => ParamKeywords,
        LeadScoreCondition.StageIs => ParamStage,
        LeadScoreCondition.TagIs => ParamTag,
        _ => null
    };
}

public sealed class LeadScoreRuleOptions
{
    public IReadOnlyList<LeadFilterOption> Sources { get; set; } = Array.Empty<LeadFilterOption>();
    public IReadOnlyList<LeadFilterOption> Stages { get; set; } = Array.Empty<LeadFilterOption>();
    public IReadOnlyList<LeadFilterOption> Tags { get; set; } = Array.Empty<LeadFilterOption>();
}

public sealed record LeadScoreRuleRow(BakkahHolding.Domain.Entities.LeadScoreRule Rule, string? ParamNameEn, string? ParamNameBn);

public sealed class LeadScoringRulesIndexModel
{
    public IReadOnlyList<LeadScoreRuleRow> Rules { get; set; } = Array.Empty<LeadScoreRuleRow>();
    public int WarmScoreThreshold { get; set; }
    public int HotScoreThreshold { get; set; }
}

public sealed class LeadScoreRuleEditModel
{
    public LeadScoreRuleForm Form { get; set; } = new();
    public LeadScoreRuleOptions Options { get; set; } = new();
}

// ---- conversion ----

public class LeadConvertBase
{
    public int LeadId { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public bool CreateAccount { get; set; } = true;
}

public sealed class LeadConvertBookingForm : LeadConvertBase
{
    public int PropertyId { get; set; }
    public BookingPaymentMode PaymentMode { get; set; } = BookingPaymentMode.Full;
    [Range(1, 600)] public int? TenureMonths { get; set; }
    [Range(0, 1000000000)] public decimal? DownPayment { get; set; }
}

public sealed class LeadConvertLeaseForm : LeadConvertBase
{
    public int PropertyId { get; set; }
    [DataType(DataType.Date)] public DateTime StartDate { get; set; } = DateTime.Today;
    [DataType(DataType.Date)] public DateTime? EndDate { get; set; }
    [Range(0.01, 1000000000)] public decimal MonthlyRent { get; set; }
    [Range(0, 1000000000)] public decimal SecurityDeposit { get; set; }
    [Range(1, 28)] public int DueDay { get; set; } = 1;
}

public sealed class LeadConvertServiceForm : LeadConvertBase
{
    public int ServiceItemId { get; set; }
    [StringLength(500)] public string? Address { get; set; }
    [DataType(DataType.Date)] public DateTime? PreferredDate { get; set; }
}

public sealed class LeadConvertPageModel<TForm> where TForm : LeadConvertBase
{
    public TForm Form { get; set; } = default!;
    public BakkahHolding.Domain.Entities.Lead Lead { get; set; } = default!;
    public LeadAccountPreview Account { get; set; } = new(LeadAccountState.NoEmail, null, null);
    public IReadOnlyList<LeadConvertOption> Options { get; set; } = Array.Empty<LeadConvertOption>();
    public string? Error { get; set; }
}

public sealed record LeadConvertHeaderModel(BakkahHolding.Domain.Entities.Lead Lead, LeadAccountPreview Account, string? Error);

public sealed class LeadScorePanelModel
{
    public BakkahHolding.Domain.Entities.Lead Lead { get; set; } = default!;
    public LeadScoreExplanation? Explanation { get; set; }
    public int WarmThreshold { get; set; }
    public int HotThreshold { get; set; }
    public string ReturnUrl { get; set; } = string.Empty;
}

public sealed class LeadConvertPanelModel
{
    public BakkahHolding.Domain.Entities.Lead Lead { get; set; } = default!;
    public LeadAccountPreview Account { get; set; } = new(LeadAccountState.NoEmail, null, null);
    public bool Converted => Lead.ConvertedBookingId != null || Lead.ConvertedLeaseId != null || Lead.ConvertedServiceRequestId != null;
}
