using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class Promotion : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string? TitleBn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionBn { get; set; }
    public string DiscountType { get; set; } = "Percentage"; // Percentage, Fixed
    public decimal DiscountValue { get; set; }
    public string? Code { get; set; } // Promo code
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public int? UsageLimit { get; set; }
    public int UsageCount { get; set; } = 0;
    public string? TermsAndConditions { get; set; }
    public string? TermsAndConditionsBn { get; set; }
    public string? BannerImage { get; set; }
}
