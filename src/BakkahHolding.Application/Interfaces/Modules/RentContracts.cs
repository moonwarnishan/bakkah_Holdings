using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// M9 Rent
// =================================================================================================

public sealed record CreateLeaseRequest(
    int PropertyId, string TenantUserId, DateTime StartDate, DateTime? EndDate, decimal MonthlyRent,
    decimal SecurityDeposit, int DueDay, int? GraceDaysOverride = null, decimal? LateFeeFixedOverride = null,
    decimal? LateFeePercentOverride = null, string? Notes = null);

public sealed record LeaseResult(bool Success, Lease? Lease, string? Error)
{
    public static LeaseResult Fail(string error) => new(false, null, error);
}

public sealed record LeaseSearch(LeaseStatus? Status = null, int? PropertyId = null, string? TenantUserId = null, int Page = 1, int PageSize = 20);

public interface ILeaseService
{
    /// <summary>Creates a Draft lease. Property must be Available (or Rented by a lease that has ended).</summary>
    Task<LeaseResult> CreateAsync(CreateLeaseRequest request, CancellationToken ct = default);
    Task<LeaseResult> UpdateAsync(int leaseId, CreateLeaseRequest request, CancellationToken ct = default);
    /// <summary>Draft -> Active: property becomes Rented.</summary>
    Task<LeaseResult> ActivateAsync(int leaseId, string adminUserId, CancellationToken ct = default);
    /// <summary>Ends/terminates: property becomes Available again (unless another active lease/booking holds it).</summary>
    Task<LeaseResult> EndAsync(int leaseId, string adminUserId, bool terminated, CancellationToken ct = default);
    Task<Lease?> GetAsync(int id, CancellationToken ct = default);
    Task<Lease?> GetForTenantAsync(int id, string tenantUserId, CancellationToken ct = default);
    Task<IReadOnlyList<Lease>> ListForTenantAsync(string tenantUserId, CancellationToken ct = default);
    Task<PagedList<Lease>> SearchAsync(LeaseSearch search, CancellationToken ct = default);
}

public sealed record LateFeeResult(decimal Fee, int DaysLate, bool InGrace);

public interface IRentInvoiceService
{
    /// <summary>Background: creates the current month's invoice for every Active lease that lacks one (idempotent per lease+period).</summary>
    Task<int> GenerateDueInvoicesAsync(DateTime asOfUtc, CancellationToken ct = default);

    /// <summary>Background: applies grace days and the configurable late-fee rule; marks Overdue. Returns count.</summary>
    Task<int> ApplyLateFeesAsync(DateTime asOfUtc, CancellationToken ct = default);

    /// <summary>Background: emails reminders on the configured days before due date. Returns count sent.</summary>
    Task<int> SendRemindersAsync(DateTime asOfUtc, CancellationToken ct = default);

    /// <summary>Pure rule: fixed + percent of Amount, only after due date + grace days. Default rule is 0.</summary>
    LateFeeResult CalculateLateFee(RentInvoice invoice, Lease lease, DateTime asOfUtc);

    Task<RentInvoice?> GetAsync(int id, CancellationToken ct = default);
    Task<RentInvoice?> GetForTenantAsync(int id, string tenantUserId, CancellationToken ct = default);
    Task<IReadOnlyList<RentInvoice>> ListForTenantAsync(string tenantUserId, CancellationToken ct = default);
    Task<IReadOnlyList<RentInvoice>> ListForLeaseAsync(int leaseId, CancellationToken ct = default);
    Task<PagedList<RentInvoice>> SearchAsync(RentInvoiceStatus? status, int? leaseId, int page = 1, int pageSize = 20, CancellationToken ct = default);

    /// <summary>"Pay now": new gateway session for the outstanding balance (ownership checked, no auto-debit).</summary>
    Task<PaymentSessionResult> PayNowAsync(int invoiceId, string tenantUserId, CancellationToken ct = default);

    /// <summary>Applies a settled payment to an invoice (from the Rent settlement handler).</summary>
    Task ApplyPaymentAsync(int invoiceId, decimal amount, DateTime paidAt, CancellationToken ct = default);

    Task VoidAsync(int invoiceId, string adminUserId, CancellationToken ct = default);
}
