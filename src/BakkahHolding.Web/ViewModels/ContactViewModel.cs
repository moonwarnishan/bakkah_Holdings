using System.ComponentModel.DataAnnotations;

namespace BakkahHolding.Web.ViewModels;

/// <summary>
/// Contact / viewing request form. Error messages are localization keys (translated where they are shown).
/// <see cref="Website"/> is a honeypot: real visitors never see it, bots fill it.
/// </summary>
public class ContactViewModel
{
    [Required(ErrorMessage = "public.contact.err.nameRequired")]
    [StringLength(100, ErrorMessage = "public.contact.err.tooLong")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "public.contact.err.emailRequired")]
    [EmailAddress(ErrorMessage = "public.contact.err.emailInvalid")]
    [StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string Email { get; set; } = string.Empty;

    [Phone(ErrorMessage = "public.contact.err.phoneInvalid")]
    [StringLength(30, ErrorMessage = "public.contact.err.tooLong")]
    public string? Phone { get; set; }

    [StringLength(200, ErrorMessage = "public.contact.err.tooLong")]
    public string? Subject { get; set; }

    [Required(ErrorMessage = "public.contact.err.messageRequired")]
    [StringLength(2000, ErrorMessage = "public.contact.err.tooLong")]
    public string Message { get; set; } = string.Empty;

    public int? PropertyId { get; set; }
    public bool IsSuccess { get; set; }

    /// <summary>Honeypot field (must stay empty).</summary>
    public string? Website { get; set; }

    /// <summary>Consent to be contacted (lead capture). Required server-side when Lead settings say so.</summary>
    public bool Consent { get; set; }
    public bool MarketingConsent { get; set; }
}
