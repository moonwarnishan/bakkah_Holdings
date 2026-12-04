using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// One payment attempt. A new Payment (and a new TranId) is created for EVERY gateway session.
/// Never soft-deleted. Status changes only through IPaymentService (idempotent ConfirmPayment).
/// </summary>
public class Payment : BaseEntity
{
    /// <summary>Unique transaction id sent to SSLCommerz as tran_id (or a BT- reference for bank transfers).</summary>
    [Required, StringLength(100)]
    public string TranId { get; set; } = string.Empty;

    public PaymentPurposeType PurposeType { get; set; }
    /// <summary>Id of the paid object: Booking.Id (Deposit/Full), Installment.Id, RentInvoice.Id, ServiceRequest.Id.</summary>
    public int PurposeRefId { get; set; }

    [StringLength(450)]
    public string? UserId { get; set; }

    public decimal Amount { get; set; }
    [StringLength(3)]
    public string Currency { get; set; } = "BDT";

    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public PaymentMethod Method { get; set; } = PaymentMethod.SslCommerz;

    [StringLength(500)] public string? Description { get; set; }

    // Gateway data
    [StringLength(200)] public string? SessionKey { get; set; }
    [StringLength(1000)] public string? GatewayPageUrl { get; set; }
    [StringLength(100)] public string? ValId { get; set; }
    [StringLength(100)] public string? BankTranId { get; set; }
    [StringLength(50)] public string? CardType { get; set; }
    [StringLength(30)] public string? GatewayStatus { get; set; }
    public decimal? StoreAmount { get; set; }
    /// <summary>SSLCommerz risk_level: 0 safe, 1 risky (=> Status Review).</summary>
    public int? RiskLevel { get; set; }
    [StringLength(200)] public string? RiskTitle { get; set; }
    [StringLength(500)] public string? FailureReason { get; set; }

    // Raw payloads kept for support and reconciliation (never shown to customers)
    public string? RawInitResponseJson { get; set; }
    public string? RawIpnJson { get; set; }
    public string? RawValidationJson { get; set; }

    // Customer snapshot sent to the gateway
    [StringLength(200)] public string? CustomerName { get; set; }
    [StringLength(200)] public string? CustomerEmail { get; set; }
    [StringLength(30)] public string? CustomerPhone { get; set; }

    public DateTime? PaidAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastCheckedAt { get; set; }
    public int CallbackCount { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }
}

/// <summary>Append-only money event log. Rows are never updated or deleted.</summary>
public class PaymentLedgerEntry
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int? PaymentId { get; set; }
    [StringLength(100)] public string? TranId { get; set; }
    public LedgerEntryType EntryType { get; set; }
    public LedgerDirection Direction { get; set; }
    public decimal Amount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";
    [StringLength(450)] public string? UserId { get; set; }
    public PaymentPurposeType? PurposeType { get; set; }
    public int? PurposeRefId { get; set; }
    /// <summary>Admin / system actor that caused the entry (null = gateway or background job).</summary>
    [StringLength(450)] public string? ActorUserId { get; set; }
    [StringLength(1000)] public string? Note { get; set; }
    public string? MetadataJson { get; set; }
}

/// <summary>Simple admin-triggered refund record. No refund policy or automation exists.</summary>
public class PaymentRefund : BaseEntity
{
    public int PaymentId { get; set; }
    public virtual Payment? Payment { get; set; }
    public decimal Amount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";
    [StringLength(1000)] public string? Reason { get; set; }
    public RefundStatus Status { get; set; } = RefundStatus.Requested;
    [StringLength(100)] public string? GatewayRefundRef { get; set; }
    [StringLength(450)] public string? RequestedByUserId { get; set; }
    public DateTime? ProcessedAt { get; set; }
}

/// <summary>A manual bank-transfer claim. An admin confirms it, which marks the linked Payment Paid.</summary>
public class BankTransferRecord : BaseEntity
{
    public int? PaymentId { get; set; }
    public virtual Payment? Payment { get; set; }
    [StringLength(450)] public string? UserId { get; set; }
    public PaymentPurposeType PurposeType { get; set; }
    public int PurposeRefId { get; set; }
    public decimal Amount { get; set; }
    [StringLength(3)] public string Currency { get; set; } = "BDT";
    [StringLength(200)] public string? BankName { get; set; }
    [StringLength(200)] public string? SenderName { get; set; }
    [StringLength(100)] public string? ReferenceNo { get; set; }
    public DateTime? TransferDate { get; set; }
    [StringLength(500)] public string? ReceiptFile { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
    public BankTransferStatus Status { get; set; } = BankTransferStatus.Submitted;
    [StringLength(450)] public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    [StringLength(1000)] public string? ReviewNote { get; set; }
}
