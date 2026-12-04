using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Application.Interfaces;

// =================================================================================================
// M7 Payments core - gateway abstraction and extra contracts (module-owned file)
// =================================================================================================

/// <summary>Everything the gateway needs to open a hosted checkout session. Amount is already validated.</summary>
public sealed record GatewayInitRequest(
    string TranId, decimal Amount, string Currency,
    string SuccessUrl, string FailUrl, string CancelUrl, string IpnUrl,
    string ProductName, string ProductCategory,
    string CustomerName, string CustomerEmail, string CustomerPhone,
    string CustomerAddress, string CustomerCity, string CustomerPostcode,
    string ReferenceValue, bool UseEmi = false, int? EmiInstallments = null);

public sealed record GatewayInitResult(bool Success, string? SessionKey, string? GatewayPageUrl, string? Error, string? RawJson);

/// <summary>Result of the gateway validation API. Amount/Currency are the ORIGINAL transaction amount and currency.</summary>
public sealed record GatewayValidation(
    bool Reachable, string? Status, string? TranId, string? ValId, decimal? Amount, string? Currency,
    string? BankTranId, string? CardType, decimal? StoreAmount, int? RiskLevel, string? RiskTitle,
    string? Error, string? RawJson)
{
    public bool IsValidStatus =>
        string.Equals(Status, "VALID", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "VALIDATED", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Result of the transaction query API (by tran_id or session key).</summary>
public sealed record GatewayQueryResult(
    bool Reachable, bool Found, string? Status, string? TranId, string? ValId, string? BankTranId,
    string? Error, string? RawJson)
{
    public bool IsValidStatus =>
        string.Equals(Status, "VALID", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "VALIDATED", StringComparison.OrdinalIgnoreCase);

    public bool IsFailedStatus =>
        string.Equals(Status, "FAILED", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "CANCELLED", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Status, "EXPIRED", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Status is "success", "failed" or "processing".</summary>
public sealed record GatewayRefundResult(bool Reachable, string Status, string? RefundRef, string? Error, string? RawJson);

/// <summary>
/// Thin gateway abstraction over SSLCommerz so the payment logic can be tested with a fake.
/// Implementations read the store id / mode / password from settings themselves and must never log credentials.
/// </summary>
public interface ISslCommerzGateway
{
    Task<GatewayInitResult> InitSessionAsync(GatewayInitRequest request, CancellationToken ct = default);
    Task<GatewayValidation> ValidateAsync(string valId, CancellationToken ct = default);
    Task<GatewayQueryResult> QueryByTranIdAsync(string tranId, CancellationToken ct = default);
    Task<GatewayQueryResult> QueryBySessionAsync(string sessionKey, CancellationToken ct = default);
    Task<GatewayRefundResult> RefundAsync(string bankTranId, decimal amount, string remarks, string referenceId, CancellationToken ct = default);
}

/// <summary>Admin decisions on payments that need a human (risk Review) - module-owned extension of IPaymentService.</summary>
public interface IPaymentAdminService
{
    /// <summary>Review -> Paid through the same settlement path (ledger ManualConfirmed).</summary>
    Task<ConfirmPaymentResult> ApproveReviewAsync(int paymentId, string adminUserId, string? note, CancellationToken ct = default);

    /// <summary>Review -> Failed (the money, if captured, can then be refunded from the admin screen).</summary>
    Task<ConfirmPaymentResult> RejectReviewAsync(int paymentId, string adminUserId, string? note, CancellationToken ct = default);

    Task<IReadOnlyList<PaymentRefund>> RefundsForPaymentAsync(int paymentId, CancellationToken ct = default);
    Task<BankTransferRecord?> BankTransferForPaymentAsync(int paymentId, CancellationToken ct = default);
}

public sealed record PurposeInfo(bool Found, decimal Outstanding, string Currency, string Reference)
{
    public static PurposeInfo NotFound { get; } = new(false, 0m, "BDT", "");
}

/// <summary>Looks up what a customer owes for a purpose, with an ownership check (no IDOR).</summary>
public interface IPaymentPurposeResolver
{
    Task<PurposeInfo> ResolveForUserAsync(PaymentPurposeType purpose, int refId, string userId, CancellationToken ct = default);
}

/// <summary>A validation problem whose message is safe to show to the customer.</summary>
public sealed class PaymentValidationException : Exception
{
    public PaymentValidationException(string message) : base(message) { }
}
