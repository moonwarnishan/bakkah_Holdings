using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BakkahHolding.Application.Services.BookingInstallments;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

/// <summary>What the customer owes right now for a booking (computed on the server, never posted).</summary>
public sealed record BookingDue(PaymentPurposeType Purpose, int RefId, decimal Amount);

/// <summary>Shared, pure rules for bookings (status sets, amount due, input normalisation).</summary>
public static class BookingRules
{
    /// <summary>Statuses that block other customers from booking the same property (Pending only while the hold lasts).</summary>
    public static readonly BookingStatus[] ActiveStatuses =
    {
        BookingStatus.Pending, BookingStatus.DepositPaid, BookingStatus.PartiallyPaid, BookingStatus.Paid, BookingStatus.Completed
    };

    public const decimal Tolerance = 0.005m;
    public const int MaxOpenPendingPerUser = 3;
    public const string PaidAfterCloseMarker = "[PAID-AFTER-CLOSE]";

    private static readonly Regex PhonePattern = new(@"^[0-9+\-\s()]{6,20}$", RegexOptions.Compiled);

    public static bool IsHoldExpired(Booking b, DateTime nowUtc) =>
        b.Status == BookingStatus.Pending && b.ReservedUntil.HasValue && b.ReservedUntil.Value <= nowUtc;

    /// <summary>
    /// Amount due now. Deposit mode: the deposit first (purpose Deposit), then the balance (purpose Full).
    /// Installment mode: the first unpaid line of the plan (down payment is line 0). Null = nothing payable.
    /// The booking must be loaded with InstallmentPlan.Installments for installment mode.
    /// </summary>
    public static BookingDue? ComputeDue(Booking b, DateTime nowUtc)
    {
        if (b.Status is BookingStatus.Cancelled or BookingStatus.Expired or BookingStatus.Completed or BookingStatus.Paid) return null;
        if (IsHoldExpired(b, nowUtc)) return null;

        if (b.PaymentMode == BookingPaymentMode.Installment)
        {
            var plan = b.InstallmentPlan;
            if (plan == null || plan.Status != InstallmentPlanStatus.Active) return null;
            var line = plan.Installments
                .Where(i => i.Status != InstallmentStatus.Paid && i.Status != InstallmentStatus.Cancelled)
                .OrderBy(i => i.Number).FirstOrDefault();
            if (line == null) return null;
            var amount = InstallmentCalculator.Round(line.OutstandingAmount);
            return amount > 0 ? new BookingDue(PaymentPurposeType.Installment, line.Id, amount) : null;
        }

        var outstanding = InstallmentCalculator.Round(b.OutstandingAmount);
        if (outstanding <= 0) return null;
        if (b.PaymentMode == BookingPaymentMode.Deposit && b.PaidAmount <= 0 && b.Status == BookingStatus.Pending)
            return new BookingDue(PaymentPurposeType.Deposit, b.Id, Math.Min(InstallmentCalculator.Round(b.DepositAmount), outstanding));
        return new BookingDue(PaymentPurposeType.Full, b.Id, outstanding);
    }

    /// <summary>The manual bank-transfer page owned by the payments module (amount is only a suggestion; the server re-checks it).</summary>
    public static string BankTransferUrl(PaymentPurposeType purpose, int refId, decimal amount) =>
        $"/User/Payments/BankTransfer?purpose={purpose}&refId={refId}&amount=" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Converts Bangla digits to ASCII so phone numbers and amounts typed in Bangla validate.</summary>
    public static string NormalizeDigits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
            sb.Append(ch >= '০' && ch <= '৯' ? (char)('0' + (ch - '০')) : ch);
        return sb.ToString();
    }

    public static bool IsValidPhone(string? phone) => !string.IsNullOrWhiteSpace(phone) && PhonePattern.IsMatch(phone);

    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 200) return false;
        try { return new MailAddress(email).Address == email.Trim(); }
        catch (FormatException) { return false; }
    }

    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string NewReferenceNo(DateTime nowUtc)
    {
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return $"BK-{nowUtc:yyyyMMdd}-{new string(chars)}";
    }

    public static string AppendNote(string? existing, string note)
    {
        var text = string.IsNullOrWhiteSpace(existing) ? note : existing + " | " + note;
        return text.Length <= 1000 ? text : text[..1000];
    }
}
