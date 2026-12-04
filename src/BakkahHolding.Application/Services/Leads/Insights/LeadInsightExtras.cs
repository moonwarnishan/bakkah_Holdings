namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// LM5 extras: lookups the report and conversion screens need that the foundation contracts do not cover.
// Implemented by the LM5 services in Infrastructure/Services/Leads/Insights.
// =================================================================================================

public sealed record LeadFilterOption(string Key, string NameEn, string? NameBn);

/// <summary>Dropdown content for the report filter. Owners / properties / projects / campaigns only list values that occur on leads inside the viewer's scope.</summary>
public sealed record LeadReportFilterOptions(
    IReadOnlyList<LeadFilterOption> Sources,
    IReadOnlyList<LeadFilterOption> Owners,
    IReadOnlyList<LeadFilterOption> Properties,
    IReadOnlyList<LeadFilterOption> Projects,
    IReadOnlyList<LeadFilterOption> Campaigns,
    IReadOnlyList<LeadFilterOption> Teams);

public interface ILeadReportLookupService
{
    Task<LeadReportFilterOptions> GetFilterOptionsAsync(LeadScope scope, CancellationToken ct = default);
}

public enum LeadAccountState
{
    /// <summary>Lead.UserId is set.</summary>
    Linked = 0,
    /// <summary>A confirmed customer account with the same email / phone exists and will be used.</summary>
    Matched = 1,
    /// <summary>No account: one can be created (the lead has an email).</summary>
    CanCreate = 2,
    /// <summary>No account and none can be created (no email on the lead).</summary>
    NoEmail = 3,
    /// <summary>An account with this email exists but its email is not confirmed: the customer must confirm it first.</summary>
    Unconfirmed = 4
}

public sealed record LeadAccountPreview(LeadAccountState State, string? AccountName, string? AccountEmail);

public sealed record LeadConvertOption(int Id, string NameEn, string? NameBn, decimal? Amount, string? Currency);

/// <summary>Pickers and the account check used by the conversion forms (LM5).</summary>
public interface ILeadConversionLookup
{
    Task<LeadAccountPreview> PreviewAccountAsync(int leadId, LeadScope scope, CancellationToken ct = default);
    /// <summary>Active properties that can be booked (Available) plus <paramref name="includePropertyId"/> when given.</summary>
    Task<IReadOnlyList<LeadConvertOption>> GetBookablePropertiesAsync(int? includePropertyId, CancellationToken ct = default);
    /// <summary>Active properties that can be leased; Amount is the listed monthly rent.</summary>
    Task<IReadOnlyList<LeadConvertOption>> GetRentablePropertiesAsync(int? includePropertyId, CancellationToken ct = default);
    /// <summary>Active service catalog items; Amount is the base price when set.</summary>
    Task<IReadOnlyList<LeadConvertOption>> GetServiceItemsAsync(int? includeItemId, CancellationToken ct = default);
}

/// <summary>One line of "why this score". NameEn starting with "@" is a localizer key (built-in lines).</summary>
public sealed record LeadScoreBreakdownItem(string NameEn, string? NameBn, int Points, int Times);

public sealed record LeadScoreExplanation(int AutoScore, IReadOnlyList<LeadScoreBreakdownItem> Items);

public interface ILeadScoreExplainer
{
    /// <summary>Read-only: what the automatic score would be right now and which rules produce it. Null when the lead is outside the scope.</summary>
    Task<LeadScoreExplanation?> ExplainAsync(int leadId, LeadScope scope, CancellationToken ct = default);
}
