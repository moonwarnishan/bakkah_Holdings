using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// M8 Booking and installments
// =================================================================================================

public sealed record CreateBookingRequest(
    int PropertyId,
    string UserId,
    BookingPaymentMode PaymentMode,
    string ContactName,
    string ContactPhone,
    string? ContactEmail,
    string? Notes,
    /// <summary>Installment mode only.</summary>
    int? TenureMonths = null,
    decimal? DownPayment = null);

public sealed record BookingResult(bool Success, Booking? Booking, string? Error)
{
    public static BookingResult Fail(string error) => new(false, null, error);
}

public sealed record BookingSearch(
    BookingStatus? Status = null, int? PropertyId = null, string? UserId = null, string? Query = null, int Page = 1, int PageSize = 20);

public interface IBookingService
{
    /// <summary>
    /// Validates the property is bookable (Available, active, priced), computes amounts from settings
    /// (deposit percent), creates the Booking, reserves the property (Status Reserved + ReservedUntil) atomically.
    /// </summary>
    Task<BookingResult> CreateAsync(CreateBookingRequest request, CancellationToken ct = default);

    /// <summary>Starts an online payment for what is due now (deposit, full, or down payment). Amount comes from the server.</summary>
    Task<PaymentSessionResult> StartPaymentAsync(int bookingId, string userId, CancellationToken ct = default);

    Task<Booking?> GetAsync(int id, CancellationToken ct = default);
    /// <summary>Ownership-checked (returns null when the booking belongs to another user).</summary>
    Task<Booking?> GetForUserAsync(int id, string userId, CancellationToken ct = default);
    Task<IReadOnlyList<Booking>> ListForUserAsync(string userId, CancellationToken ct = default);
    Task<PagedList<Booking>> SearchAsync(BookingSearch search, CancellationToken ct = default);

    /// <summary>Customer or admin cancel. Releases the property. Paid money is NOT refunded automatically.</summary>
    Task<BookingResult> CancelAsync(int bookingId, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default);

    /// <summary>Admin marks the sale completed: property becomes Sold.</summary>
    Task<BookingResult> CompleteAsync(int bookingId, string adminUserId, CancellationToken ct = default);

    /// <summary>Background: expires unpaid bookings past ReservedUntil and releases their properties. Returns count.</summary>
    Task<int> ExpireStaleAsync(CancellationToken ct = default);

    /// <summary>Recomputes Property.Status from active bookings/leases (single source of truth for status changes).</summary>
    Task RecomputePropertyStatusAsync(int propertyId, CancellationToken ct = default);
}

public sealed record InstallmentLine(int Number, DateTime DueDate, decimal Amount);

public sealed record InstallmentPreview(
    decimal TotalAmount, decimal DownPayment, decimal FinancedAmount, decimal InterestPercent, decimal InterestAmount,
    int TenureMonths, IReadOnlyList<InstallmentLine> Lines);

public sealed record CreateInstallmentPlanRequest(
    int BookingId, int TenureMonths, decimal DownPayment, decimal InterestPercent, DateTime? FirstDueDate,
    bool UseGatewayEmiForDownPayment = false, int? GatewayEmiInstallments = null);

public interface IInstallmentService
{
    /// <summary>Tenures the admin enabled in settings (empty = installments off).</summary>
    IReadOnlyList<int> AvailableTenures();

    /// <summary>Pure calculation (no database). Last line absorbs rounding. Interest default 0.</summary>
    InstallmentPreview Preview(decimal total, decimal downPayment, int tenureMonths, decimal interestPercent, DateTime firstDueDate);

    Task<InstallmentPlan> CreatePlanAsync(CreateInstallmentPlanRequest request, CancellationToken ct = default);
    Task<InstallmentPlan?> GetPlanForBookingAsync(int bookingId, CancellationToken ct = default);
    Task<InstallmentPlan?> GetPlanForUserAsync(int planId, string userId, CancellationToken ct = default);
    Task<Installment?> GetInstallmentForUserAsync(int installmentId, string userId, CancellationToken ct = default);
    Task<IReadOnlyList<InstallmentPlan>> ListPlansForUserAsync(string userId, CancellationToken ct = default);
    Task<PagedList<InstallmentPlan>> SearchPlansAsync(InstallmentPlanStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default);

    /// <summary>"Pay now": new gateway session for the installment's outstanding balance (ownership checked).</summary>
    Task<PaymentSessionResult> PayInstallmentAsync(int installmentId, string userId, CancellationToken ct = default);

    /// <summary>Applies a settled payment to an installment (called from the Installment settlement handler).</summary>
    Task ApplyPaymentAsync(int installmentId, decimal amount, DateTime paidAt, CancellationToken ct = default);

    /// <summary>Background: marks past-due installments Overdue (+ late fee rule). Returns count.</summary>
    Task<int> MarkOverdueAsync(DateTime asOfUtc, CancellationToken ct = default);

    Task CancelPlanAsync(int planId, string adminUserId, CancellationToken ct = default);
}
