using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

public class ServiceCategory : BaseEntity
{
    [Required, StringLength(150)] public string Slug { get; set; } = string.Empty;
    [Required, StringLength(200)] public string NameEn { get; set; } = string.Empty;
    [StringLength(200)] public string? NameBn { get; set; }
    [StringLength(1000)] public string? DescriptionEn { get; set; }
    [StringLength(1000)] public string? DescriptionBn { get; set; }
    [StringLength(100)] public string? Icon { get; set; }
    [StringLength(500)] public string? Image { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<ServiceItem> Items { get; set; } = new List<ServiceItem>();

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
    public string? Description(string? lang) => Bilingual.Pick(lang, DescriptionEn, DescriptionBn);
}

public class ServiceItem : BaseEntity
{
    public int ServiceCategoryId { get; set; }
    public virtual ServiceCategory? Category { get; set; }

    [Required, StringLength(150)] public string Slug { get; set; } = string.Empty;
    [Required, StringLength(200)] public string NameEn { get; set; } = string.Empty;
    [StringLength(200)] public string? NameBn { get; set; }
    [StringLength(500)] public string? SummaryEn { get; set; }
    [StringLength(500)] public string? SummaryBn { get; set; }
    public string? DescriptionEn { get; set; }
    public string? DescriptionBn { get; set; }
    [StringLength(500)] public string? Image { get; set; }

    /// <summary>Starting / fixed price. Null = "price on request" (admin quotes after the request).</summary>
    public decimal? BasePrice { get; set; }
    [StringLength(100)] public string? PriceUnitEn { get; set; }
    [StringLength(100)] public string? PriceUnitBn { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";
    /// <summary>When true the customer pays online (BasePrice) while requesting; otherwise admin quotes first.</summary>
    public bool RequirePaymentOnRequest { get; set; }
    [StringLength(200)] public string? DurationEn { get; set; }
    [StringLength(200)] public string? DurationBn { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsFeatured { get; set; }

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
    public string? Summary(string? lang) => Bilingual.Pick(lang, SummaryEn, SummaryBn);
    public string? Description(string? lang) => Bilingual.Pick(lang, DescriptionEn, DescriptionBn);
    public string? PriceUnit(string? lang) => Bilingual.Pick(lang, PriceUnitEn, PriceUnitBn);
}

public class ServiceRequest : BaseEntity
{
    [Required, StringLength(40)] public string ReferenceNo { get; set; } = string.Empty;

    public int ServiceItemId { get; set; }
    public virtual ServiceItem? ServiceItem { get; set; }

    [Required, StringLength(450)] public string UserId { get; set; } = string.Empty;

    [StringLength(200)] public string ContactName { get; set; } = string.Empty;
    [StringLength(30)] public string ContactPhone { get; set; } = string.Empty;
    [StringLength(200)] public string? ContactEmail { get; set; }
    [StringLength(500)] public string? Address { get; set; }
    public int? PropertyId { get; set; }
    public DateTime? PreferredDate { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }

    public ServiceRequestStatus Status { get; set; } = ServiceRequestStatus.New;

    public decimal? QuotedAmount { get; set; }
    public decimal? FinalAmount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";
    /// <summary>Latest payment created for this request (Payment.Id).</summary>
    public int? PaymentId { get; set; }
    public bool IsPaid { get; set; }

    [StringLength(450)] public string? AssignedProviderUserId { get; set; }
    public DateTime? AssignedAt { get; set; }
    [StringLength(2000)] public string? ProviderNotes { get; set; }
    [StringLength(2000)] public string? AdminNotes { get; set; }
    public DateTime? CompletedAt { get; set; }
}
