using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>A customer booking of a Bakkah-owned property (purchase). Drives Property.Status.</summary>
public class Booking : BaseEntity
{
    [Required, StringLength(40)] public string ReferenceNo { get; set; } = string.Empty;

    public int PropertyId { get; set; }
    public virtual Property? Property { get; set; }

    [Required, StringLength(450)] public string UserId { get; set; } = string.Empty;

    public BookingStatus Status { get; set; } = BookingStatus.Pending;
    public BookingPaymentMode PaymentMode { get; set; } = BookingPaymentMode.Full;

    public decimal TotalPrice { get; set; }
    /// <summary>Percentage snapshot taken from settings at booking time (0 when not used).</summary>
    public decimal DepositPercent { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal PaidAmount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";

    [StringLength(200)] public string? ContactName { get; set; }
    [StringLength(30)] public string? ContactPhone { get; set; }
    [StringLength(200)] public string? ContactEmail { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    [StringLength(1000)] public string? AdminNotes { get; set; }

    /// <summary>Reservation hold: unpaid bookings release the property after this time.</summary>
    public DateTime? ReservedUntil { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    public int? InstallmentPlanId { get; set; }
    public virtual InstallmentPlan? InstallmentPlan { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }

    public decimal OutstandingAmount => Math.Max(0, TotalPrice - PaidAmount);
}

public class InstallmentPlan : BaseEntity
{
    public int BookingId { get; set; }
    public virtual Booking? Booking { get; set; }

    public decimal TotalAmount { get; set; }
    public decimal DownPayment { get; set; }
    public decimal FinancedAmount { get; set; }
    /// <summary>Flat interest percentage over the financed amount. Default 0.</summary>
    public decimal InterestPercent { get; set; }
    public int TenureMonths { get; set; }
    public DateTime StartDate { get; set; }
    public InstallmentPlanStatus Status { get; set; } = InstallmentPlanStatus.Active;
    [StringLength(3)] public string Currency { get; set; } = "BDT";

    /// <summary>Optional SSLCommerz card EMI for the down payment (emi_option / emi_selected_inst).</summary>
    public bool UseGatewayEmiForDownPayment { get; set; }
    public int? GatewayEmiInstallments { get; set; }

    public virtual ICollection<Installment> Installments { get; set; } = new List<Installment>();

    [Timestamp] public byte[]? RowVersion { get; set; }
}

public class Installment : BaseEntity
{
    public int InstallmentPlanId { get; set; }
    public virtual InstallmentPlan? Plan { get; set; }

    /// <summary>1-based sequence; 0 is reserved for the down payment line.</summary>
    public int Number { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal LateFee { get; set; }
    public InstallmentStatus Status { get; set; } = InstallmentStatus.Pending;
    public DateTime? PaidAt { get; set; }
    /// <summary>When the last reminder e-mail was sent (persisted so restarts and several instances never repeat a day's mail).</summary>
    public DateTime? LastReminderAt { get; set; }
    public int ReminderCount { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }

    public decimal OutstandingAmount => Math.Max(0, Amount + LateFee - PaidAmount);
}
