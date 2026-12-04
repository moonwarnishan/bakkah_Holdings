using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

public class Lease : BaseEntity
{
    public int PropertyId { get; set; }
    public virtual Property? Property { get; set; }

    [Required, StringLength(450)] public string TenantUserId { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public decimal MonthlyRent { get; set; }
    public decimal SecurityDeposit { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";

    /// <summary>Day of month (1-28) the invoice is due.</summary>
    public int DueDay { get; set; } = 1;

    /// <summary>Optional per-lease overrides; null means use the site-wide rule from settings.</summary>
    public int? GraceDaysOverride { get; set; }
    public decimal? LateFeeFixedOverride { get; set; }
    public decimal? LateFeePercentOverride { get; set; }

    public LeaseStatus Status { get; set; } = LeaseStatus.Draft;
    [StringLength(1000)] public string? Notes { get; set; }
    public DateTime? TerminatedAt { get; set; }

    public virtual ICollection<RentInvoice> Invoices { get; set; } = new List<RentInvoice>();
}

public class RentInvoice : BaseEntity
{
    [Required, StringLength(40)] public string InvoiceNo { get; set; } = string.Empty;

    public int LeaseId { get; set; }
    public virtual Lease? Lease { get; set; }

    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public DateTime DueDate { get; set; }

    public decimal Amount { get; set; }
    public decimal LateFee { get; set; }
    public decimal PaidAmount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";

    public RentInvoiceStatus Status { get; set; } = RentInvoiceStatus.Unpaid;
    public DateTime? PaidAt { get; set; }

    public int ReminderCount { get; set; }
    public DateTime? LastReminderAt { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }

    public decimal OutstandingAmount => Math.Max(0, Amount + LateFee - PaidAmount);
}
