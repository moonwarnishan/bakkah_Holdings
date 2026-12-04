using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;

namespace BakkahHolding.Web.Models.Bookings;

/// <summary>Posted by the "Book now" form. The down payment is a string so Bangla digits can be normalised.</summary>
public sealed class BookingFormModel
{
    public int PropertyId { get; set; }
    public BookingPaymentMode PaymentMode { get; set; } = BookingPaymentMode.Full;
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    public string? Notes { get; set; }
    public int? TenureMonths { get; set; }
    public string? DownPayment { get; set; }

    [BindNever, ValidateNever] public BookingQuote? Quote { get; set; }
}

public sealed class BookingDetailsViewModel
{
    public Booking Booking { get; set; } = null!;
    public IReadOnlyList<BookingPaymentRow> Payments { get; set; } = Array.Empty<BookingPaymentRow>();
    /// <summary>What the customer owes right now (null = nothing payable).</summary>
    public BookingDue? Due { get; set; }
    public bool GatewayAvailable { get; set; }
    public bool BankTransferEnabled { get; set; }
    public decimal GatewayCap { get; set; }
    public bool CanCancel { get; set; }
    public bool HoldExpired { get; set; }
}

public sealed class BookingListViewModel
{
    public IReadOnlyList<Booking> Bookings { get; set; } = Array.Empty<Booking>();
}

public sealed class AdminBookingListViewModel
{
    public PagedList<Booking> Bookings { get; set; } = PagedList<Booking>.Empty();
    public BookingStatus? Status { get; set; }
    public string? Query { get; set; }
}

public sealed class AdminBookingDetailsViewModel
{
    public Booking Booking { get; set; } = null!;
    public IReadOnlyList<BookingPaymentRow> Payments { get; set; } = Array.Empty<BookingPaymentRow>();
}

public sealed class PlanListViewModel
{
    public IReadOnlyList<InstallmentPlan> Plans { get; set; } = Array.Empty<InstallmentPlan>();
}

public sealed class PlanDetailsViewModel
{
    public InstallmentPlan Plan { get; set; } = null!;
    public BookingDue? Next { get; set; }
    public bool GatewayAvailable { get; set; }
    public bool BankTransferEnabled { get; set; }
    public decimal GatewayCap { get; set; }
    public IReadOnlyList<BookingPaymentRow> Payments { get; set; } = Array.Empty<BookingPaymentRow>();
}

public sealed class AdminPlanListViewModel
{
    public PagedList<InstallmentPlan> Plans { get; set; } = PagedList<InstallmentPlan>.Empty();
    public InstallmentPlanStatus? Status { get; set; }
}

/// <summary>Input of the shared schedule table partial (_InstallmentSchedule).</summary>
public sealed class ScheduleViewModel
{
    public InstallmentPlan Plan { get; set; } = null!;
    /// <summary>Customer view: show "Pay now" / bank transfer actions.</summary>
    public bool AllowPay { get; set; }
    /// <summary>Admin view: show "Send reminder".</summary>
    public bool AllowRemind { get; set; }
    public decimal GatewayCap { get; set; }
    public bool GatewayAvailable { get; set; }
    public bool BankTransferEnabled { get; set; }
}
