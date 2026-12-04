using System.ComponentModel.DataAnnotations;

namespace BakkahHolding.Web.ViewModels;

/// <summary>
/// Post model of the public lead endpoints (LeadCapture/*). Error messages are localizer keys. <see cref="Website"/> is a honeypot:
/// real visitors never see it, bots fill it. Source, form and interest are decided by the endpoint, never by the post.
/// </summary>
public class LeadCaptureForm
{
    [StringLength(100, ErrorMessage = "public.contact.err.tooLong")]
    public string? Name { get; set; }

    [StringLength(30, ErrorMessage = "public.contact.err.tooLong")]
    public string? Phone { get; set; }

    [StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string? Email { get; set; }

    [StringLength(2000, ErrorMessage = "public.contact.err.tooLong")]
    public string? Message { get; set; }

    public int? PropertyId { get; set; }
    public int? ProjectId { get; set; }
    public int? ServiceItemId { get; set; }

    public bool Consent { get; set; }
    public bool MarketingConsent { get; set; }

    /// <summary>Honeypot (must stay empty).</summary>
    public string? Website { get; set; }

    /// <summary>Local URL to go back to (checked with SafeReturnUrl).</summary>
    public string? ReturnUrl { get; set; }
}
