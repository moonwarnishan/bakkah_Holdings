using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

public sealed record PagedList<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);
    public static PagedList<T> Empty(int page = 1, int pageSize = 20) => new(Array.Empty<T>(), page, pageSize, 0);
}

// =================================================================================================
// M7 Payments core
// =================================================================================================

/// <summary>What a module (M6/M8/M9) passes to start a payment. Amount is validated server-side against caps.</summary>
public sealed record CreatePaymentRequest(
    PaymentPurposeType Purpose,
    int PurposeRefId,
    decimal Amount,
    string Currency,
    string? UserId,
    string CustomerName,
    string? CustomerEmail,
    string? CustomerPhone,
    string ProductName,
    string ProductCategory = "General",
    string? CustomerAddress = null,
    string? CustomerCity = null,
    string? CustomerPostcode = null,
    /// <summary>Optional SSLCommerz card EMI (down payments): emi_option=1, emi_selected_inst.</summary>
    bool UseGatewayEmi = false,
    int? EmiInstallments = null);

public sealed record PaymentSessionResult(
    bool Success, int PaymentId, string TranId, string? RedirectUrl, string? Error, bool ExceedsGatewayCap = false)
{
    public static PaymentSessionResult Fail(string error, bool exceedsCap = false) => new(false, 0, "", null, error, exceedsCap);
}

/// <summary>Fields posted back by SSLCommerz to success/fail/cancel/ipn endpoints (all optional strings).</summary>
public sealed record GatewayCallback(
    string Source,                 // "success" | "fail" | "cancel" | "ipn" | "reconcile"
    string? TranId, string? ValId, string? Status, string? Amount, string? Currency,
    string? BankTranId, string? RawJson);

public sealed record ConfirmPaymentResult(
    bool Success, PaymentStatus Status, int PaymentId, bool AlreadyProcessed, string? Message, PaymentPurposeType? Purpose = null, int? PurposeRefId = null);

/// <summary>Raised to modules after a payment becomes Paid (or Refunded). One handler per purpose.</summary>
public sealed record PaymentSettlement(
    int PaymentId, string TranId, PaymentPurposeType Purpose, int PurposeRefId,
    decimal Amount, string Currency, string? UserId, PaymentStatus Status);

/// <summary>
/// Implemented by M6 (Service), M8 (Deposit/Full/Installment) and M9 (Rent). Registered as
/// IPaymentSettlementHandler; IPaymentService invokes every handler whose Purpose matches. Must be idempotent.
/// </summary>
public interface IPaymentSettlementHandler
{
    PaymentPurposeType Purpose { get; }
    Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default);
}

public sealed record PaymentSearch(
    PaymentStatus? Status = null, PaymentPurposeType? Purpose = null, PaymentMethod? Method = null,
    string? Query = null, DateTime? From = null, DateTime? To = null, string? UserId = null, int Page = 1, int PageSize = 20);

public sealed record PaymentListItem(
    int Id, string TranId, PaymentPurposeType Purpose, int PurposeRefId, decimal Amount, string Currency,
    PaymentStatus Status, PaymentMethod Method, string? CustomerName, DateTime CreatedAt, DateTime? PaidAt);

public interface IPaymentService
{
    /// <summary>Creates a Payment (new TranId per attempt), calls SSLCommerz init and returns the redirect URL.</summary>
    Task<PaymentSessionResult> CreateSessionAsync(CreatePaymentRequest request, CancellationToken ct = default);

    /// <summary>
    /// Idempotent. Validates with the SSLCommerz validation API (tran_id exists, amount, currency, status
    /// VALID/VALIDATED), then marks Paid exactly once and notifies <see cref="IPaymentSettlementHandler"/>s.
    /// risk_level 1 => Review. Safe to call from success redirect, IPN and reconciliation.
    /// </summary>
    Task<ConfirmPaymentResult> ConfirmPaymentAsync(string tranId, GatewayCallback? callback = null, CancellationToken ct = default);

    /// <summary>Failed / cancelled browser return. Never downgrades a Paid payment.</summary>
    Task<ConfirmPaymentResult> MarkNotCompletedAsync(string tranId, PaymentStatus status, string? reason, GatewayCallback? callback = null, CancellationToken ct = default);

    /// <summary>Asks the gateway for the current state of a transaction (transaction query API) and reconciles it.</summary>
    Task<ConfirmPaymentResult> QueryAsync(string tranId, CancellationToken ct = default);

    /// <summary>Called by the reconciliation BackgroundService: queries pending payments, expires stale ones. Returns count changed.</summary>
    Task<int> ReconcilePendingAsync(CancellationToken ct = default);

    Task<Payment?> GetAsync(int id, CancellationToken ct = default);
    Task<Payment?> GetByTranIdAsync(string tranId, CancellationToken ct = default);
    /// <summary>Ownership-checked read for customers (null when the payment belongs to someone else).</summary>
    Task<Payment?> GetForUserAsync(int id, string userId, CancellationToken ct = default);
    Task<PagedList<PaymentListItem>> SearchAsync(PaymentSearch search, CancellationToken ct = default);

    /// <summary>Admin "Test connection": calls the gateway init with the saved credentials and reports success without creating a payment.</summary>
    Task<GatewayTestResult> TestConnectionAsync(CancellationToken ct = default);

    /// <summary>Plain admin-triggered refund record (no policy/automation). Marks the payment Refunded and writes the ledger.</summary>
    Task<PaymentRefund> RecordRefundAsync(int paymentId, decimal amount, string? reason, string actorUserId, CancellationToken ct = default);
}

public sealed record GatewayTestResult(bool Success, string Message);

public interface IPaymentLedgerService
{
    Task AppendAsync(PaymentLedgerEntry entry, CancellationToken ct = default);
    Task<IReadOnlyList<PaymentLedgerEntry>> ForPaymentAsync(int paymentId, CancellationToken ct = default);
    Task<PagedList<PaymentLedgerEntry>> SearchAsync(DateTime? from, DateTime? to, LedgerEntryType? type, int page = 1, int pageSize = 50, CancellationToken ct = default);
}

public sealed record SubmitBankTransferRequest(
    PaymentPurposeType Purpose, int PurposeRefId, decimal Amount, string Currency, string UserId,
    string? BankName, string? SenderName, string ReferenceNo, DateTime? TransferDate, string? ReceiptFile, string? Notes);

public interface IBankTransferService
{
    /// <summary>Creates a pending Payment (Method=BankTransfer) and a Submitted BankTransferRecord.</summary>
    Task<BankTransferRecord> SubmitAsync(SubmitBankTransferRequest request, CancellationToken ct = default);
    /// <summary>Admin confirms: marks the Payment Paid through the same settlement path as the gateway.</summary>
    Task<ConfirmPaymentResult> ConfirmAsync(int recordId, string adminUserId, string? note, CancellationToken ct = default);
    Task RejectAsync(int recordId, string adminUserId, string? note, CancellationToken ct = default);
    Task<PagedList<BankTransferRecord>> ListAsync(BankTransferStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default);
    Task<BankTransferRecord?> GetAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<BankTransferRecord>> ListForUserAsync(string userId, CancellationToken ct = default);
}

// =================================================================================================
// Reporting
// =================================================================================================

public sealed record PaymentSummary(
    decimal TotalPaid, decimal TotalPending, decimal TotalRefunded, int PaidCount, int PendingCount, int ReviewCount, int FailedCount);

public sealed record RevenuePoint(DateTime Day, decimal Amount);

public interface IReportingService
{
    Task<PaymentSummary> GetPaymentSummaryAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<IReadOnlyList<RevenuePoint>> GetDailyRevenueAsync(DateTime from, DateTime to, CancellationToken ct = default);
    Task<IReadOnlyDictionary<PaymentPurposeType, decimal>> GetRevenueByPurposeAsync(DateTime? from, DateTime? to, CancellationToken ct = default);
    Task<int> CountOverdueInstallmentsAsync(CancellationToken ct = default);
    Task<int> CountOverdueRentInvoicesAsync(CancellationToken ct = default);
}
