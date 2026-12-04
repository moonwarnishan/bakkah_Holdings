using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Agent : BaseEntity
{
    [Required(ErrorMessage = "val.name.is.required")]
    [StringLength(200, ErrorMessage = "val.name.cannot.exceed.200.characters")]
    public string Name { get; set; } = string.Empty;
    public string? Slug { get; set; }
    [EmailAddress(ErrorMessage = "val.invalid.email.address")]
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Photo { get; set; }
    public string? Description { get; set; }
    public string? Bio { get; set; }
    // Bangla variants
    public string? BioBn { get; set; }
    public string? DescriptionBn { get; set; }
    public string? Address { get; set; }
    public string? LicenseNumber { get; set; }
    public string? Specialization { get; set; }
    public string? WhatsApp { get; set; }
    public string? FacebookUrl { get; set; }
    public string? TwitterUrl { get; set; }
    public string? LinkedInUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<Property> Properties { get; set; } = new List<Property>();

    /// <summary>
    /// Number of active listings, filled by AgentService for public pages with one grouped COUNT
    /// query (instead of loading every listing just to show a number). Not stored in the database.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int? ActiveListingCount { get; set; }
}
