namespace BakkahHolding.Application.Interfaces;

/// <summary>One day of paid revenue for the dashboard chart.</summary>
public sealed record DashboardRevenueDay(DateTime Day, decimal Amount);

/// <summary>Commerce numbers for the admin home page. Every figure is computed server side; nothing is trusted from the client.</summary>
public sealed class AdminCommerceStats
{
    public int PendingBookings { get; set; }
    public int ActiveBookings { get; set; }
    public int ActiveLeases { get; set; }
    public int OverdueInstallments { get; set; }
    public int OverdueRentInvoices { get; set; }
    public int PendingBankTransfers { get; set; }
    public int PaymentsInReview { get; set; }
    public int NewServiceRequests { get; set; }
    public int OpenServiceRequests { get; set; }
    public decimal PaidLast30Days { get; set; }
    public decimal PendingPaymentsTotal { get; set; }
    public List<DashboardRevenueDay> Revenue { get; set; } = new();
}

/// <summary>Numbers for a customer's own home page (always scoped to one user id).</summary>
public sealed class CustomerCommerceStats
{
    public int ActiveBookings { get; set; }
    public int OutstandingInstallments { get; set; }
    public int OverdueInstallments { get; set; }
    public DateTime? NextInstallmentDue { get; set; }
    public decimal NextInstallmentAmount { get; set; }
    public int UnpaidRentInvoices { get; set; }
    public decimal RentOutstanding { get; set; }
    public DateTime? NextRentDue { get; set; }
    public int OpenServiceRequests { get; set; }
    public int AwaitingPaymentServiceRequests { get; set; }
    public int AssignedJobs { get; set; }
    public int PaidPayments { get; set; }
}

public interface IDashboardStatsService
{
    Task<AdminCommerceStats> GetAdminCommerceAsync(int days = 14, CancellationToken ct = default);

    Task<CustomerCommerceStats> GetCustomerCommerceAsync(string userId, CancellationToken ct = default);

    /// <summary>Pending-work counters keyed by menu catalog key (property-requests, bank-transfers, ...). Cached for a short time.</summary>
    Task<IReadOnlyDictionary<string, int>> GetMenuBadgesAsync(CancellationToken ct = default);
}
