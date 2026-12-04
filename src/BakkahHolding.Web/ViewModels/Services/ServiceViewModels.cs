using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewModels.Marketplace;

// View models of the M6 Services module. Error messages are localized keys resolved by ServiceValidationMessages
// (data annotation messages below are keys: the views render them through the localizer).

/// <summary>How the customer pays for a service item (maps onto BasePrice / RequirePaymentOnRequest).</summary>
public enum ServicePriceType
{
    /// <summary>Fixed price; the customer pays online while requesting.</summary>
    Fixed = 0,
    /// <summary>"Starting from" price; the office confirms the final amount.</summary>
    StartingFrom = 1,
    /// <summary>No price shown; the office sends a quote after the request.</summary>
    Quote = 2
}

public class ServiceCategoryForm
{
    public int Id { get; set; }

    [StringLength(150), RegularExpression("^[a-z0-9-]*$", ErrorMessage = "services.val.slug")]
    public string? Slug { get; set; }

    [Required(ErrorMessage = "services.val.nameEn"), StringLength(200)]
    public string NameEn { get; set; } = "";

    [StringLength(200)] public string? NameBn { get; set; }
    [StringLength(1000)] public string? DescriptionEn { get; set; }
    [StringLength(1000)] public string? DescriptionBn { get; set; }

    [StringLength(100), RegularExpression("^[a-z0-9-]*$", ErrorMessage = "services.val.icon")]
    public string? Icon { get; set; }

    public string? Image { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public static ServiceCategoryForm From(ServiceCategory c) => new()
    {
        Id = c.Id, Slug = c.Slug, NameEn = c.NameEn, NameBn = c.NameBn, DescriptionEn = c.DescriptionEn,
        DescriptionBn = c.DescriptionBn, Icon = c.Icon, Image = c.Image, SortOrder = c.SortOrder, IsActive = c.IsActive
    };

    public ServiceCategory ToEntity() => new()
    {
        Id = Id, Slug = Slug ?? "", NameEn = NameEn, NameBn = NameBn, DescriptionEn = DescriptionEn,
        DescriptionBn = DescriptionBn, Icon = Icon, Image = Image, SortOrder = SortOrder, IsActive = IsActive
    };
}

public class ServiceItemForm
{
    public int Id { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "services.val.category")]
    public int ServiceCategoryId { get; set; }

    [StringLength(150), RegularExpression("^[a-z0-9-]*$", ErrorMessage = "services.val.slug")]
    public string? Slug { get; set; }

    [Required(ErrorMessage = "services.val.nameEn"), StringLength(200)]
    public string NameEn { get; set; } = "";

    [StringLength(200)] public string? NameBn { get; set; }
    [StringLength(500)] public string? SummaryEn { get; set; }
    [StringLength(500)] public string? SummaryBn { get; set; }
    public string? DescriptionEn { get; set; }
    public string? DescriptionBn { get; set; }
    public string? Image { get; set; }

    public ServicePriceType PriceType { get; set; } = ServicePriceType.Quote;

    [Range(0, 100000000, ErrorMessage = "services.val.price")]
    public decimal? BasePrice { get; set; }

    [StringLength(100)] public string? PriceUnitEn { get; set; }
    [StringLength(100)] public string? PriceUnitBn { get; set; }

    [StringLength(3, MinimumLength = 3, ErrorMessage = "services.val.currency")]
    public string Currency { get; set; } = "BDT";

    [StringLength(200)] public string? DurationEn { get; set; }
    [StringLength(200)] public string? DurationBn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsFeatured { get; set; }

    public static ServiceItemForm From(ServiceItem i) => new()
    {
        Id = i.Id, ServiceCategoryId = i.ServiceCategoryId, Slug = i.Slug, NameEn = i.NameEn, NameBn = i.NameBn,
        SummaryEn = i.SummaryEn, SummaryBn = i.SummaryBn, DescriptionEn = i.DescriptionEn, DescriptionBn = i.DescriptionBn,
        Image = i.Image, BasePrice = i.BasePrice,
        PriceType = i.BasePrice == null ? ServicePriceType.Quote
            : i.RequirePaymentOnRequest ? ServicePriceType.Fixed : ServicePriceType.StartingFrom,
        PriceUnitEn = i.PriceUnitEn, PriceUnitBn = i.PriceUnitBn, Currency = i.Currency,
        DurationEn = i.DurationEn, DurationBn = i.DurationBn, SortOrder = i.SortOrder, IsActive = i.IsActive,
        IsFeatured = i.IsFeatured
    };

    public ServiceItem ToEntity() => new()
    {
        Id = Id, ServiceCategoryId = ServiceCategoryId, Slug = Slug ?? "", NameEn = NameEn, NameBn = NameBn,
        SummaryEn = SummaryEn, SummaryBn = SummaryBn, DescriptionEn = DescriptionEn, DescriptionBn = DescriptionBn,
        Image = Image,
        BasePrice = PriceType == ServicePriceType.Quote ? null : BasePrice,
        RequirePaymentOnRequest = PriceType == ServicePriceType.Fixed,
        PriceUnitEn = PriceUnitEn, PriceUnitBn = PriceUnitBn, Currency = Currency,
        DurationEn = DurationEn, DurationBn = DurationBn, SortOrder = SortOrder, IsActive = IsActive,
        IsFeatured = IsFeatured
    };
}

public class ServiceItemsIndexModel
{
    public PagedList<ServiceItem> Page { get; set; } = PagedList<ServiceItem>.Empty();
    public IReadOnlyList<ServiceCategory> Categories { get; set; } = Array.Empty<ServiceCategory>();
    public int? CategoryId { get; set; }
    public string? Query { get; set; }
}

/// <summary>Public request form (POST /services/request/{id}).</summary>
public class ServiceRequestForm
{
    [Required(ErrorMessage = "services.val.name"), StringLength(200, MinimumLength = 2, ErrorMessage = "services.val.name")]
    public string ContactName { get; set; } = "";

    [Required(ErrorMessage = "services.val.phone"), StringLength(30), RegularExpression(@"^[0-9+\-\s()]{6,30}$", ErrorMessage = "services.val.phone")]
    public string ContactPhone { get; set; } = "";

    [StringLength(200), EmailAddress(ErrorMessage = "services.val.email")]
    public string? ContactEmail { get; set; }

    [Required(ErrorMessage = "services.val.address"), StringLength(500, MinimumLength = 5, ErrorMessage = "services.val.address")]
    public string? Address { get; set; }

    public DateTime? PreferredDate { get; set; }

    [StringLength(2000, ErrorMessage = "services.val.notes")]
    public string? Notes { get; set; }

    public int? PropertyId { get; set; }
}

public class ServiceRequestPageModel
{
    public ServiceItem Item { get; set; } = null!;
    public ServiceRequestForm Form { get; set; } = new();
}

public class ServiceRequestsIndexModel
{
    public PagedList<ServiceRequest> Page { get; set; } = PagedList<ServiceRequest>.Empty();
    public IReadOnlyList<ServiceCategory> Categories { get; set; } = Array.Empty<ServiceCategory>();
    public ServiceRequestStatus? Status { get; set; }
    public int? CategoryId { get; set; }
    public string? Query { get; set; }
}

public class AdminServiceRequestDetailsModel
{
    public ServiceRequest Request { get; set; } = null!;
    public IReadOnlyList<ServiceProviderOption> Providers { get; set; } = Array.Empty<ServiceProviderOption>();
    public string? AssignedProviderName { get; set; }
    public string? CustomerAccountEmail { get; set; }
}

public class ProviderRequestsIndexModel
{
    public PagedList<ServiceRequest> Page { get; set; } = PagedList<ServiceRequest>.Empty();
    public ServiceRequestStatus? Status { get; set; }
}

public class UserServiceRequestDetailsModel
{
    public ServiceRequest Request { get; set; } = null!;
    public bool CanPay { get; set; }
    public bool CanConfirm { get; set; }
    public bool CanCancel { get; set; }
    public bool BankTransferHint { get; set; }
}
