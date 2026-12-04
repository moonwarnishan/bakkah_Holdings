using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewModels.Payments;

/// <summary>Pagination footer data shared by the payment list screens (query string is rebuilt per link).</summary>
public sealed record PagerModel(string Path, int Page, int TotalPages, IReadOnlyDictionary<string, string?> Query);

public sealed class PaymentsIndexViewModel
{
    public required PagedList<PaymentListItem> Result { get; init; }
    public required PaymentSummary Summary { get; init; }
    public PaymentStatus? Status { get; init; }
    public PaymentPurposeType? Purpose { get; init; }
    public PaymentMethod? Method { get; init; }
    public string? Query { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
}

public sealed class PaymentDetailsViewModel
{
    public required Payment Payment { get; init; }
    public required IReadOnlyList<PaymentLedgerEntry> Ledger { get; init; }
    public required IReadOnlyList<PaymentRefund> Refunds { get; init; }
    public BankTransferRecord? BankTransfer { get; init; }
    public decimal RefundableAmount { get; init; }
    public string? UserEmail { get; init; }
}

public sealed class RefundForm
{
    [Range(0.01, 100000000)]
    public decimal Amount { get; set; }

    [StringLength(1000)]
    public string? Reason { get; set; }
}

public sealed class ReviewNoteForm
{
    [StringLength(1000)]
    public string? Note { get; set; }
}

public sealed class BankTransfersIndexViewModel
{
    public required PagedList<BankTransferRecord> Result { get; init; }
    public BankTransferStatus? Status { get; init; }
}

public sealed class LedgerIndexViewModel
{
    public required PagedList<PaymentLedgerEntry> Result { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public LedgerEntryType? Type { get; init; }
}

public sealed class PaymentResultViewModel
{
    public required string TranId { get; init; }
    public required PaymentStatus Status { get; init; }
    public required PaymentMethod Method { get; init; }
    public required PaymentPurposeType Purpose { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "BDT";
    public DateTime? PaidAt { get; init; }
    public string? ContinueUrl { get; init; }
    public bool CanRefresh { get; init; }
}

public sealed class UserPaymentsViewModel
{
    public required PagedList<PaymentListItem> Payments { get; init; }
    public required IReadOnlyList<BankTransferRecord> Transfers { get; init; }
}

public sealed class UserPaymentDetailsViewModel
{
    public required Payment Payment { get; init; }
    public BankTransferRecord? BankTransfer { get; init; }
}

public sealed class BankTransferForm
{
    public PaymentPurposeType Purpose { get; set; }
    public int RefId { get; set; }

    [Range(0.01, 100000000)]
    public decimal Amount { get; set; }

    [StringLength(200)]
    public string? BankName { get; set; }

    [StringLength(200)]
    public string? SenderName { get; set; }

    [Required, StringLength(100)]
    public string? ReferenceNo { get; set; }

    [DataType(DataType.Date)]
    public DateTime? TransferDate { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    // Filled by the controller for display only (never trusted on post).
    public string? TargetReference { get; set; }
    public decimal Outstanding { get; set; }
    public string Currency { get; set; } = "BDT";
}

/// <summary>Admin payment settings screen. Numbers are kept as text so invalid input is shown back as typed.</summary>
public sealed class PaymentSettingsForm
{
    public bool GatewayEnabled { get; set; }

    [StringLength(100)]
    public string? StoreId { get; set; }

    /// <summary>Write-only. Never pre-filled. Empty keeps the stored password.</summary>
    [StringLength(200)]
    public string? NewStorePassword { get; set; }

    public bool ClearStorePassword { get; set; }

    public string Mode { get; set; } = "sandbox";
    public string? MaxGatewayAmount { get; set; }
    public string? MinGatewayAmount { get; set; }
    public string? PaymentExpiryMinutes { get; set; }

    public bool BankEnabled { get; set; }
    [StringLength(200)] public string? BankName { get; set; }
    [StringLength(200)] public string? BankAccountName { get; set; }
    [StringLength(100)] public string? BankAccountNumber { get; set; }
    [StringLength(200)] public string? BankBranch { get; set; }
    [StringLength(50)] public string? BankRouting { get; set; }
    [StringLength(50)] public string? BankSwift { get; set; }
    [StringLength(2000)] public string? BankInstructionsEn { get; set; }
    [StringLength(2000)] public string? BankInstructionsBn { get; set; }

    public string? DepositPercent { get; set; }
    public string? ReservationHoldHours { get; set; }
    public string? LateFeeFixed { get; set; }
    public string? LateFeePercent { get; set; }
    public string? GraceDays { get; set; }
    public string? ReminderDays { get; set; }
    public string? EmiTenures { get; set; }
    public bool GatewayEmiEnabled { get; set; }
}
