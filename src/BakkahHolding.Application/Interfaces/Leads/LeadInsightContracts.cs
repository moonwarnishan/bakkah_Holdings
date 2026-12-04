using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// LEADS: scoring, conversion, reports (LM5) and import / export (LM1)
// =================================================================================================

public sealed record LeadScoreResult(int Score, int Delta, LeadTemperature Temperature, IReadOnlyList<string> AppliedRuleNames);

public interface ILeadScoringService
{
    /// <summary>
    /// Re-evaluates the active score rules for the lead and saves Score + Temperature (thresholds from LeadSettings). Does nothing when
    /// Lead.ScoreIsManual (returns the current values). Writes a ScoreChanged activity when the score changes. Called by LeadService,
    /// pipeline and activity code after create / merge / stage change / activity.
    /// </summary>
    Task<LeadScoreResult> ScoreAsync(int leadId, LeadScoreTrigger trigger, CancellationToken ct = default);

    /// <summary>Manual override (needs leads.edit): sets score and/or temperature and ScoreIsManual = true; pass clearOverride to return to automatic scoring.</summary>
    Task<LeadResult> SetManualAsync(int leadId, int? score, LeadTemperature? temperature, bool clearOverride, LeadScope scope, string actorUserId, CancellationToken ct = default);

    Task<IReadOnlyList<LeadScoreRule>> GetRulesAsync(CancellationToken ct = default);
    Task<LeadScoreRule?> GetRuleAsync(int id, CancellationToken ct = default);
    Task<LeadResult> SaveRuleAsync(LeadScoreRule rule, string actorUserId, CancellationToken ct = default);
    Task<LeadResult> DeleteRuleAsync(int id, string actorUserId, CancellationToken ct = default);

    /// <summary>Recompute all open, non-manual leads (admin button, batched). Returns the count changed.</summary>
    Task<int> RecomputeAllAsync(CancellationToken ct = default);
}

public sealed record LeadConvertToBooking(int LeadId, int PropertyId, BookingPaymentMode PaymentMode, int? TenureMonths = null, decimal? DownPayment = null, string? Notes = null);

public sealed record LeadConvertToLease(int LeadId, int PropertyId, DateTime StartDate, DateTime? EndDate, decimal MonthlyRent, decimal SecurityDeposit, int DueDay, string? Notes = null);

public sealed record LeadConvertToServiceRequest(int LeadId, int ServiceItemId, string? Address = null, DateTime? PreferredDate = null, string? Notes = null);

/// <summary>Conversion outcome. TargetId is the Booking / Lease / ServiceRequest id. ErrorKey e.g. leads.err.noAccount, leads.err.closed.</summary>
public sealed record LeadConversionResult(bool Success, string? ErrorKey, int? LeadId, int? TargetId, string? TargetReference = null, string? ServiceError = null)
{
    public static LeadConversionResult Fail(string errorKey, string? serviceError = null) => new(false, errorKey, null, null, null, serviceError);
}

public interface ILeadConversionService
{
    /// <summary>
    /// Resolves the customer account (Lead.UserId, else the user whose email/phone matches, else creates a customer account from the
    /// lead when <paramref name="createAccountIfMissing"/>), calls IBookingService.CreateAsync carrying contact + interest, then moves the lead
    /// to the first Won stage, stores ConvertedBookingId, links UserId, logs Converted. Atomic from the lead's point of view: if the
    /// booking fails the lead is untouched. Needs leads.convert (+ lead visible).
    /// </summary>
    Task<LeadConversionResult> ConvertToBookingAsync(LeadConvertToBooking request, bool createAccountIfMissing, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Creates a Draft lease through ILeaseService.CreateAsync. Same rules as booking.</summary>
    Task<LeadConversionResult> ConvertToLeaseAsync(LeadConvertToLease request, bool createAccountIfMissing, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Submits through IServiceRequestService.SubmitAsync. Same rules as booking.</summary>
    Task<LeadConversionResult> ConvertToServiceRequestAsync(LeadConvertToServiceRequest request, bool createAccountIfMissing, LeadScope scope, string actorUserId, CancellationToken ct = default);

    /// <summary>Called after a user registers or confirms email: links every lead (open or closed, not anonymized) whose normalized email or phone matches to the new account. Returns the number linked.</summary>
    Task<int> LinkUserAccountAsync(string userId, string? email, string? phone, CancellationToken ct = default);
}

// ---- Reports ----

public sealed record LeadReportFilter(
    DateTime? FromUtc = null, DateTime? ToUtc = null, int? SourceId = null, string? OwnerUserId = null,
    int? PropertyId = null, int? ProjectId = null, string? Campaign = null, int? TeamId = null);

public sealed record LeadFunnelRow(int StageId, string NameEn, string? NameBn, LeadStageType Type, string ColorToken, int Count, int Reached, decimal ConversionFromPrevious);

public enum LeadReportDimension { Stage = 0, Source = 1, Campaign = 2, Agent = 3, Property = 4 }

public sealed record LeadConversionRow(string Key, string LabelEn, string? LabelBn, int Total, int Won, int Lost, int Open, decimal WinRate, decimal WonValue);

public sealed record LeadResponseTimeSummary(int Measured, double AverageMinutes, double MedianMinutes, int WithinSla, int BreachedSla, int SlaOff, IReadOnlyList<LeadConversionRow> ByAgent);

public sealed record LeadLostReasonRow(int? ReasonId, string NameEn, string? NameBn, int Count, decimal Share);

public sealed record LeadAgingBucket(string LabelKey, int FromDays, int? ToDays, int Count);

public sealed record LeadForecastRow(int StageId, string NameEn, string? NameBn, int Count, decimal Value, int WinProbability, decimal WeightedValue);

public sealed record LeadKpiSummary(int Total, int Open, int Won, int Lost, int NewInPeriod, int Overdue, int Unassigned, decimal WinRate, decimal WonValue, double AverageFirstResponseMinutes);

/// <summary>Every method applies the LeadScope (an agent only sees reports about the leads they may view) and the filter.</summary>
public interface ILeadReportService
{
    Task<LeadKpiSummary> GetSummaryAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadFunnelRow>> GetFunnelAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadConversionRow>> GetConversionAsync(LeadReportDimension dimension, LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<LeadResponseTimeSummary> GetResponseTimeAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadLostReasonRow>> GetLostReasonsAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadAgingBucket>> GetAgingAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
    Task<IReadOnlyList<LeadForecastRow>> GetForecastAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default);
}

// ---- Import / export (LM1) ----

public sealed record LeadImportColumnMap(IReadOnlyDictionary<string, int> FieldToColumnIndex);

public sealed record LeadImportPreview(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> SampleRows, int TotalRows, IReadOnlyDictionary<string, int> SuggestedMap);

public sealed record LeadImportRowError(int RowNumber, string ErrorKey, string? Detail);

public sealed record LeadImportResult(int Created, int MergedAsDuplicate, int Rejected, string BatchId, IReadOnlyList<LeadImportRowError> Errors);

public interface ILeadImportExportService
{
    /// <summary>Field names the mapper understands: name, phone, email, message, source, interest, property, project, area, budgetMin, budgetMax, language, ownerEmail, tags.</summary>
    IReadOnlyList<string> ImportFields { get; }

    /// <summary>CSV template (UTF-8 with BOM) with the header row.</summary>
    byte[] GetImportTemplate();

    Task<LeadImportPreview> PreviewAsync(Stream csv, CancellationToken ct = default);

    /// <summary>Each row goes through ILeadService.CreateOrMergeAsync (so duplicates merge automatically). Needs leads.import. Max rows from settings. SuppressNotifications = true.</summary>
    /// <param name="allowOwnerColumn">False when the importer lacks leads.assign: the ownerEmail column is ignored.</param>
    /// <param name="hideMergeOutcome">True when the importer cannot see every lead: merged rows are reported as created (no existence oracle).</param>
    Task<LeadImportResult> ImportAsync(Stream csv, LeadImportColumnMap map, string defaultSourceCode, string actorUserId, CancellationToken ct = default,
        bool allowOwnerColumn = true, bool hideMergeOutcome = false);

    /// <summary>CSV of the leads matching the filter INSIDE the scope. Cells beginning with = + - @ are prefixed with a quote (formula injection). Audited. Needs leads.export.</summary>
    Task<byte[]> ExportAsync(LeadSearchQuery filter, LeadScope scope, string actorUserId, CancellationToken ct = default);
}
