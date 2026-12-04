using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// M9 Rent: additions to the contract interfaces (kept in separate files owned by the Rent module).

public sealed record RentParty(string UserId, string Name, string? Email, string? Phone);

public sealed record RentPropertyOption(int Id, string Title, string? TitleBn, decimal? RentAmount, PropertyStatus Status);

public sealed record RentInvoiceFilter(
    RentInvoiceStatus? Status = null, int? LeaseId = null, int? PropertyId = null, string? TenantUserId = null,
    bool OverdueOnly = false, DateTime? DueFrom = null, DateTime? DueTo = null, string? Query = null,
    int Page = 1, int PageSize = 20);

public sealed record RentInvoiceTotals(int Count, decimal Billed, decimal Paid, decimal Outstanding);

/// <summary>Extra rent operations the interface contract does not cover (partial payments, filters, lookups).</summary>
public interface IRentSupportService
{
    /// <summary>Tenant pays an invoice online. Amount null = full outstanding balance; partial amounts are allowed.</summary>
    Task<PaymentSessionResult> PayInvoiceAsync(int invoiceId, string tenantUserId, decimal? amount, CancellationToken ct = default);

    Task<PagedList<RentInvoice>> SearchInvoicesAsync(RentInvoiceFilter filter, CancellationToken ct = default);
    Task<RentInvoiceTotals> TotalsAsync(RentInvoiceFilter filter, CancellationToken ct = default);

    /// <summary>Paid payments (gateway or confirmed bank transfer) applied to the invoice, oldest first.</summary>
    Task<IReadOnlyList<Payment>> PaidPaymentsForInvoiceAsync(int invoiceId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, RentParty>> GetPartiesAsync(IEnumerable<string> userIds, CancellationToken ct = default);
    Task<RentParty?> FindPartyByEmailAsync(string email, CancellationToken ct = default);
    Task<IReadOnlyList<RentPropertyOption>> ListRentablePropertiesAsync(int? includePropertyId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<int, Property>> GetPropertiesAsync(IEnumerable<int> propertyIds, CancellationToken ct = default);

    /// <summary>Background: ends Active leases whose EndDate has passed; property becomes Available again. Returns count.</summary>
    Task<int> EndExpiredLeasesAsync(DateTime asOfUtc, CancellationToken ct = default);
}
