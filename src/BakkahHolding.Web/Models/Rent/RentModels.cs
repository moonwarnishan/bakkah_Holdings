using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.Models.Rent;

/// <summary>Admin create/edit lease form. Validation is done in ILeaseService with localized messages.</summary>
public class LeaseFormModel
{
    public int? Id { get; set; }
    public int PropertyId { get; set; }
    public string? TenantEmail { get; set; }
    public DateTime StartDate { get; set; } = DateTime.UtcNow.Date;
    public DateTime? EndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal SecurityDeposit { get; set; }
    public int DueDay { get; set; } = 1;
    public int? GraceDaysOverride { get; set; }
    public decimal? LateFeeFixedOverride { get; set; }
    public decimal? LateFeePercentOverride { get; set; }
    public string? Notes { get; set; }

    public IReadOnlyList<RentPropertyOption> Properties { get; set; } = Array.Empty<RentPropertyOption>();
}

public class LeaseListViewModel
{
    public PagedList<Lease> Leases { get; set; } = PagedList<Lease>.Empty();
    public IReadOnlyDictionary<string, RentParty> Tenants { get; set; } = new Dictionary<string, RentParty>();
    public LeaseStatus? Status { get; set; }
    public int? PropertyId { get; set; }
}

public class LeaseDetailsViewModel
{
    public Lease Lease { get; set; } = null!;
    public RentParty? Tenant { get; set; }
    public IReadOnlyList<RentInvoice> Invoices { get; set; } = Array.Empty<RentInvoice>();
}

public class InvoiceListViewModel
{
    public PagedList<RentInvoice> Invoices { get; set; } = PagedList<RentInvoice>.Empty();
    public IReadOnlyDictionary<string, RentParty> Tenants { get; set; } = new Dictionary<string, RentParty>();
    public RentInvoiceFilter Filter { get; set; } = new();
    public RentInvoiceTotals Totals { get; set; } = new(0, 0, 0, 0);
    public bool OverdueView { get; set; }
}

public class InvoiceDetailsViewModel
{
    public RentInvoice Invoice { get; set; } = null!;
    public RentParty? Tenant { get; set; }
    public IReadOnlyList<Payment> Payments { get; set; } = Array.Empty<Payment>();
    public bool IsAdmin { get; set; }
    public bool BankTransferEnabled { get; set; }
    public bool GatewayAvailable { get; set; }
}

/// <summary>Input of the shared pager partial (Views/Shared/Rent/_Pager.cshtml).</summary>
public sealed record RentPagerModel(int Page, int TotalPages, int Total, Func<int, string> Url);
