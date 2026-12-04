using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Property : BaseEntity
{
    [Required(ErrorMessage = "val.title.is.required")]
    [StringLength(300, ErrorMessage = "val.title.cannot.exceed.300.characters")]
    public string Title { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public string? Description { get; set; }
    [Range(0, double.MaxValue, ErrorMessage = "val.price.must.be.a.positive.value")]
    public decimal Price { get; set; }
    public string? PriceLabel { get; set; }
    public bool IsNegotiable { get; set; } = false;
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? Country { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? Bedrooms { get; set; }
    public int? Bathrooms { get; set; }
    public int? Garages { get; set; }
    public decimal? Area { get; set; }
    public string? AreaUnit { get; set; } = "sqft";
    public int? YearBuilt { get; set; }
    public string? FeaturedImage { get; set; }
    public string? VideoUrl { get; set; }
    public string? VirtualTourUrl { get; set; }
    public string? Facilities { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsPremiumListing { get; set; } = false;
    public bool IsPrimeLocation { get; set; } = false;
    public bool IsActive { get; set; } = true;
    public bool IsVerified { get; set; } = true; // Admin verified - User properties need verification
    public string? CreatedByUserId { get; set; } // User who created this property (null if created by admin/agent)
    public string? AdminFeedback { get; set; } // Admin suggestions/feedback for property owner
    public PropertyStatus Status { get; set; } = PropertyStatus.Available;

    // Bangla variants
    public string? TitleBn { get; set; }
    public string? DescriptionBn { get; set; }

    // Commerce: currency of Price (BDT default) and, for rental listings, the rent amount/period.
    [StringLength(3)]
    public string? CurrencyCode { get; set; }
    public decimal? RentAmount { get; set; }
    public BakkahHolding.Domain.Enums.RentPeriod? RentPeriod { get; set; }
    /// <summary>Set while Status is Reserved (an unpaid/partially paid booking holds the property).</summary>
    public DateTime? ReservedUntil { get; set; }

    public int? PropertyTypeId { get; set; }
    public virtual PropertyType? PropertyType { get; set; }

    public int? PropertyCategoryId { get; set; }
    public virtual PropertyCategory? PropertyCategory { get; set; }

    public int? AgentId { get; set; }
    public virtual Agent? Agent { get; set; }

    public virtual ICollection<PropertyImage> Images { get; set; } = new List<PropertyImage>();
}

public enum PropertyStatus
{
    Available,
    Sold,
    Rented,
    Pending,
    /// <summary>Held by a booking (appended last so stored integer values stay valid).</summary>
    Reserved
}
