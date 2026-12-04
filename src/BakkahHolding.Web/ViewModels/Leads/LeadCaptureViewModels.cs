using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewModels.Leads;

/// <summary>Quick add (phone call, walk-in, manual entry, referral). Error messages are localizer keys.</summary>
public class LeadQuickAddModel
{
    [Required(ErrorMessage = "public.contact.err.nameRequired"), StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string Name { get; set; } = string.Empty;

    [StringLength(40, ErrorMessage = "public.contact.err.tooLong")]
    public string? Phone { get; set; }

    [StringLength(256, ErrorMessage = "public.contact.err.tooLong")]
    public string? Email { get; set; }

    [StringLength(4000, ErrorMessage = "public.contact.err.tooLong")]
    public string? Message { get; set; }

    [Required(ErrorMessage = "leads.capture.err.sourceRequired"), StringLength(40)]
    public string SourceCode { get; set; } = string.Empty;

    public LeadInterestType InterestType { get; set; } = LeadInterestType.Unknown;
    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    public int? ServiceItemId { get; set; }

    [Range(0, 1_000_000_000_000, ErrorMessage = "leads.capture.err.invalidAmount")]
    public decimal? BudgetMin { get; set; }

    [Range(0, 1_000_000_000_000, ErrorMessage = "leads.capture.err.invalidAmount")]
    public decimal? BudgetMax { get; set; }

    [StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string? PreferredArea { get; set; }

    public LeadTimeline Timeline { get; set; } = LeadTimeline.Unknown;

    [StringLength(5)]
    public string PreferredLanguage { get; set; } = "en";

    [StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string? ReferredBy { get; set; }

    /// <summary>The person agreed (by phone or in person) to be contacted; recorded as consent evidence.</summary>
    public bool ConsentGiven { get; set; }
}

public sealed record LeadPickItem(int Id, string Label);

public sealed class LeadQuickAddPage
{
    public LeadQuickAddModel Form { get; set; } = new();
    public IReadOnlyList<(string Code, string Label)> Sources { get; set; } = Array.Empty<(string, string)>();
    public IReadOnlyList<LeadPickItem> Properties { get; set; } = Array.Empty<LeadPickItem>();
    public IReadOnlyList<LeadPickItem> Projects { get; set; } = Array.Empty<LeadPickItem>();
    public IReadOnlyList<LeadPickItem> Services { get; set; } = Array.Empty<LeadPickItem>();
}

public sealed class LeadQuickAddResultModel
{
    public LeadSubmitOutcome Outcome { get; set; }
    public int? LeadId { get; set; }
    public string? ReferenceNo { get; set; }
    /// <summary>False when the existing lead belongs to someone the user may not see (no link, no reference).</summary>
    public bool Visible { get; set; }
}

public sealed class LeadImportPreviewPage
{
    public string Token { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int TotalRows { get; set; }
    public IReadOnlyList<string> Headers { get; set; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> SampleRows { get; set; } = Array.Empty<IReadOnlyList<string>>();
    public IReadOnlyList<string> Fields { get; set; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, int> SuggestedMap { get; set; } = new Dictionary<string, int>();
    public IReadOnlyList<(string Code, string Label)> Sources { get; set; } = Array.Empty<(string, string)>();
    public int MaxRows { get; set; }
}

public sealed class LeadImportIndexPage
{
    public int MaxRows { get; set; }
    public IReadOnlyList<string> Fields { get; set; } = Array.Empty<string>();
}

public sealed class LeadImportResultPage
{
    public LeadImportResult Result { get; set; } = new(0, 0, 0, string.Empty, Array.Empty<LeadImportRowError>());
}

/// <summary>Lead settings owned by LM1 (/Admin/LeadCaptureSettings).</summary>
public class LeadCaptureSettingsForm
{
    [Range(0, 3650, ErrorMessage = "leads.capture.err.invalidNumber")]
    public int ReopenWindowDays { get; set; }

    public bool RequireConsent { get; set; }

    [StringLength(2000, ErrorMessage = "public.contact.err.tooLong")]
    public string ConsentTextEn { get; set; } = string.Empty;

    [StringLength(2000, ErrorMessage = "public.contact.err.tooLong")]
    public string ConsentTextBn { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "public.contact.err.tooLong")]
    public string ConsentVersion { get; set; } = "1";

    [Range(1, 50000, ErrorMessage = "leads.capture.err.invalidNumber")]
    public int ImportMaxRows { get; set; }

    [Range(0, 100, ErrorMessage = "leads.capture.err.invalidNumber")]
    public int DuplicateScoreBump { get; set; }
}
