namespace BakkahHolding.Domain.Enums;

public enum PaymentPurposeType { Deposit = 0, Full = 1, Installment = 2, Rent = 3, Service = 4 }

public enum PaymentStatus { Pending = 0, Paid = 1, Failed = 2, Cancelled = 3, Expired = 4, Review = 5, Refunded = 6 }

public enum PaymentMethod { SslCommerz = 0, BankTransfer = 1 }

public enum LedgerEntryType
{
    Initiated = 0,
    GatewayCallback = 1,
    Validated = 2,
    Paid = 3,
    Failed = 4,
    Cancelled = 5,
    Expired = 6,
    ReviewFlagged = 7,
    Refunded = 8,
    ManualConfirmed = 9,
    Adjustment = 10,
    ReconcileChecked = 11
}

public enum LedgerDirection { None = 0, Credit = 1, Debit = 2 }

public enum RefundStatus { Requested = 0, Completed = 1, Failed = 2 }

public enum BankTransferStatus { Submitted = 0, Confirmed = 1, Rejected = 2 }

public enum BookingStatus { Pending = 0, DepositPaid = 1, PartiallyPaid = 2, Paid = 3, Completed = 4, Cancelled = 5, Expired = 6 }

public enum BookingPaymentMode { Full = 0, Deposit = 1, Installment = 2 }

public enum InstallmentPlanStatus { Active = 0, Completed = 1, Defaulted = 2, Cancelled = 3 }

public enum InstallmentStatus { Pending = 0, PartiallyPaid = 1, Paid = 2, Overdue = 3, Cancelled = 4 }

public enum LeaseStatus { Draft = 0, Active = 1, Ended = 2, Terminated = 3 }

public enum RentInvoiceStatus { Unpaid = 0, PartiallyPaid = 1, Paid = 2, Overdue = 3, Void = 4 }

public enum ServiceRequestStatus { New = 0, Quoted = 1, Confirmed = 2, Assigned = 3, InProgress = 4, Completed = 5, Cancelled = 6, Rejected = 7 }

public enum MenuLocation { Header = 0, Footer = 1 }

public enum RentPeriod { Monthly = 0, Quarterly = 1, Yearly = 2 }
