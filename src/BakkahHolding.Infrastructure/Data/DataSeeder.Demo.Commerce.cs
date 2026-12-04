using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// Demo seed: bookings with instalment schedules, leases with rent invoices, payments and ledger, service requests.
/// Property status is set to match the sample rows (Reserved / Sold / Rented) because the booking and lease services are not involved.
/// </summary>
public static partial class DataSeeder
{
    private static async Task SeedDemoCommerceAsync(ApplicationDbContext context, DemoUsers u)
    {
        var customer = u.Customer;
        var now = DateTime.UtcNow;
        var today = now.Date;

        var sale = await context.Properties.FirstOrDefaultAsync(p => p.Slug == "demo-apartment-banani");
        if (sale != null && !await context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.ReferenceNo == "BK-DEMO-0001"))
        {
            var until = now.AddHours(24);
            context.Bookings.Add(new Booking
            {
                ReferenceNo = "BK-DEMO-0001", PropertyId = sale.Id, UserId = customer.Id, Status = BookingStatus.Pending, PaymentMode = BookingPaymentMode.Full,
                TotalPrice = sale.Price, Currency = "BDT", ContactName = "Demo Customer", ContactPhone = "01700000000", ContactEmail = DemoCustomerEmail,
                Notes = "Demo booking for development.", ReservedUntil = until
            });
            sale.Status = PropertyStatus.Reserved;
            sale.ReservedUntil = until;
        }

        var rent = await context.Properties.FirstOrDefaultAsync(p => p.Slug == "demo-rent-gulshan");
        if (rent != null && !await context.Leases.IgnoreQueryFilters().AnyAsync(l => l.PropertyId == rent.Id))
        {
            var periodStart = new DateTime(today.Year, today.Month, 1);
            var lease = new Lease
            {
                PropertyId = rent.Id, TenantUserId = customer.Id, StartDate = periodStart, EndDate = periodStart.AddYears(1).AddDays(-1),
                MonthlyRent = rent.RentAmount ?? 65000m, SecurityDeposit = 130000m, Currency = "BDT", DueDay = 5, Status = LeaseStatus.Active, Notes = "Demo lease for development."
            };
            lease.Invoices.Add(new RentInvoice
            {
                InvoiceNo = $"RI-DEMO-{periodStart:yyyyMM}", PeriodStart = periodStart, PeriodEnd = periodStart.AddMonths(1).AddDays(-1),
                DueDate = periodStart.AddDays(4), Amount = lease.MonthlyRent, Currency = "BDT", Status = RentInvoiceStatus.Unpaid
            });
            context.Leases.Add(lease);
            rent.Status = PropertyStatus.Rented;
        }
        await context.SaveChangesAsync();

        if (await context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.ReferenceNo == "BK-DEMO-0002")) return;

        var props = await context.Properties.Where(p => p.Slug != null).ToDictionaryAsync(p => p.Slug!);
        Property? P(string s) => props.GetValueOrDefault(s);
        var khulshi = P("khulshi-hillside-apartment");
        var dhanmondi = P("dhanmondi-family-flat");
        var cox = P("coxs-bazar-sea-view-apartment");
        var khulna = P("khulna-shop-for-sale");
        var bashRent = P("bashundhara-flat-for-rent");
        if (khulshi == null || dhanmondi == null || cox == null || khulna == null || bashRent == null) return;

        // ---- Bookings
        var b2 = new Booking
        {
            ReferenceNo = "BK-DEMO-0002", PropertyId = khulshi.Id, UserId = u.Customer2.Id, Status = BookingStatus.PartiallyPaid, PaymentMode = BookingPaymentMode.Installment,
            TotalPrice = khulshi.Price, DepositPercent = 20, DepositAmount = khulshi.Price * 0.2m, PaidAmount = khulshi.Price * 0.2m + 3 * 280000m, Currency = "BDT",
            ContactName = "Sabrina Rahman", ContactPhone = "01711000002", ContactEmail = u.Customer2.Email, Notes = "24-month instalment plan.", ConfirmedAt = today.AddMonths(-5), CreatedAt = today.AddMonths(-5)
        };
        var b3 = new Booking
        {
            ReferenceNo = "BK-DEMO-0003", PropertyId = dhanmondi.Id, UserId = u.Customer3.Id, Status = BookingStatus.Completed, PaymentMode = BookingPaymentMode.Full,
            TotalPrice = dhanmondi.Price, PaidAmount = dhanmondi.Price, Currency = "BDT", ContactName = "Mahmudul Karim", ContactPhone = "01811000003", ContactEmail = u.Customer3.Email,
            Notes = "Paid by bank transfer.", AdminNotes = "Documents handed over.", ConfirmedAt = today.AddDays(-40), CreatedAt = today.AddDays(-45)
        };
        var b4 = new Booking
        {
            ReferenceNo = "BK-DEMO-0004", PropertyId = cox.Id, UserId = customer.Id, Status = BookingStatus.DepositPaid, PaymentMode = BookingPaymentMode.Deposit,
            TotalPrice = cox.Price, DepositPercent = 10, DepositAmount = cox.Price * 0.1m, PaidAmount = cox.Price * 0.1m, Currency = "BDT", ContactName = "Demo Customer",
            ContactPhone = "01700000000", ContactEmail = DemoCustomerEmail, Notes = "Balance due within 30 days.", ReservedUntil = now.AddDays(21), ConfirmedAt = today.AddDays(-9), CreatedAt = today.AddDays(-9)
        };
        var b5 = new Booking
        {
            ReferenceNo = "BK-DEMO-0005", PropertyId = khulna.Id, UserId = u.Customer2.Id, Status = BookingStatus.Cancelled, PaymentMode = BookingPaymentMode.Deposit,
            TotalPrice = khulna.Price, DepositPercent = 10, DepositAmount = khulna.Price * 0.1m, PaidAmount = 0, Currency = "BDT", ContactName = "Sabrina Rahman",
            ContactPhone = "01711000002", ContactEmail = u.Customer2.Email, Notes = "Cancelled by customer.", CancelledAt = today.AddDays(-14), CreatedAt = today.AddDays(-25)
        };
        context.Bookings.AddRange(b2, b3, b4, b5);
        khulshi.Status = PropertyStatus.Reserved; dhanmondi.Status = PropertyStatus.Sold; cox.Status = PropertyStatus.Reserved; cox.ReservedUntil = b4.ReservedUntil;
        await context.SaveChangesAsync();

        // ---- Instalment plan for booking 2: down payment + 3 paid, 1 overdue, the rest due in the future
        var plan = new InstallmentPlan
        {
            BookingId = b2.Id, TotalAmount = b2.TotalPrice, DownPayment = b2.DepositAmount, FinancedAmount = b2.TotalPrice - b2.DepositAmount, InterestPercent = 0,
            TenureMonths = 24, StartDate = today.AddMonths(-5), Status = InstallmentPlanStatus.Active, CreatedAt = today.AddMonths(-5)
        };
        for (var n = 1; n <= 24; n++)
        {
            var due = plan.StartDate.AddMonths(n);
            var paid = n <= 3;
            var overdue = n == 4;
            plan.Installments.Add(new Installment
            {
                Number = n, DueDate = due, Amount = 280000m, PaidAmount = paid ? 280000m : 0, LateFee = overdue ? 2800m : 0,
                Status = paid ? InstallmentStatus.Paid : overdue ? InstallmentStatus.Overdue : InstallmentStatus.Pending,
                PaidAt = paid ? due.AddDays(-1) : null, ReminderCount = overdue ? 2 : 0, LastReminderAt = overdue ? today.AddDays(-2) : null
            });
        }
        context.InstallmentPlans.Add(plan);
        await context.SaveChangesAsync();
        b2.InstallmentPlanId = plan.Id;

        // ---- Lease 2 with rent invoices: 4 paid, 1 overdue (with late fee), current month unpaid
        var l2Start = new DateTime(today.Year, today.Month, 1).AddMonths(-5);
        var lease2 = new Lease
        {
            PropertyId = bashRent.Id, TenantUserId = u.Customer2.Id, StartDate = l2Start, EndDate = l2Start.AddYears(1).AddDays(-1), MonthlyRent = bashRent.RentAmount ?? 45000m,
            SecurityDeposit = 90000m, Currency = "BDT", DueDay = 5, Status = LeaseStatus.Active, Notes = "Twelve-month lease, rent due on the 5th."
        };
        for (var m = 0; m < 6; m++)
        {
            var ps = l2Start.AddMonths(m);
            var status = m < 4 ? RentInvoiceStatus.Paid : m == 4 ? RentInvoiceStatus.Overdue : RentInvoiceStatus.Unpaid;
            lease2.Invoices.Add(new RentInvoice
            {
                InvoiceNo = $"RI-DEMO-L2-{ps:yyyyMM}", PeriodStart = ps, PeriodEnd = ps.AddMonths(1).AddDays(-1), DueDate = ps.AddDays(4), Amount = lease2.MonthlyRent, Currency = "BDT",
                Status = status, PaidAmount = status == RentInvoiceStatus.Paid ? lease2.MonthlyRent : 0, LateFee = status == RentInvoiceStatus.Overdue ? 1500m : 0,
                PaidAt = status == RentInvoiceStatus.Paid ? ps.AddDays(3) : null, ReminderCount = status == RentInvoiceStatus.Overdue ? 3 : 0
            });
        }
        context.Leases.Add(lease2);
        bashRent.Status = PropertyStatus.Rented;
        await context.SaveChangesAsync();

        // ---- Payments and ledger
        var inst = plan.Installments.OrderBy(i => i.Number).ToList();
        var invoices = lease2.Invoices.OrderBy(i => i.PeriodStart).ToList();
        var b1 = await context.Bookings.IgnoreQueryFilters().FirstOrDefaultAsync(b => b.ReferenceNo == "BK-DEMO-0001");

        var pays = new List<(Payment Pay, LedgerEntryType[] Steps)>();
        int seq = 0;
        Payment Pay(ApplicationUser who, PaymentPurposeType purpose, int refId, decimal amount, PaymentStatus status, PaymentMethod method, string desc, DateTime when, string? failure = null, string? card = null, params LedgerEntryType[] steps)
        {
            seq++;
            var p = new Payment
            {
                TranId = $"DEMO-PAY-{seq:D4}", PurposeType = purpose, PurposeRefId = refId, UserId = who.Id, Amount = amount, Currency = "BDT", Status = status, Method = method,
                Description = desc, CustomerName = $"{who.FirstName} {who.LastName}", CustomerEmail = who.Email, CustomerPhone = who.PhoneNumber, CreatedAt = when, FailureReason = failure,
                PaidAt = status is PaymentStatus.Paid or PaymentStatus.Refunded ? when.AddMinutes(3) : null, ExpiresAt = status == PaymentStatus.Pending ? now.AddHours(2) : null,
                GatewayStatus = status switch { PaymentStatus.Paid or PaymentStatus.Refunded => "VALID", PaymentStatus.Failed => "FAILED", PaymentStatus.Cancelled => "CANCELLED", _ => null },
                CardType = method == PaymentMethod.SslCommerz && status is PaymentStatus.Paid or PaymentStatus.Refunded ? card : null,
                ValId = status is PaymentStatus.Paid or PaymentStatus.Refunded && method == PaymentMethod.SslCommerz ? $"DEMOVAL{seq:D6}" : null,
                BankTranId = status is PaymentStatus.Paid or PaymentStatus.Refunded && method == PaymentMethod.SslCommerz ? $"DEMOBANK{seq:D6}" : null,
                StoreAmount = status == PaymentStatus.Paid && method == PaymentMethod.SslCommerz ? Math.Round(amount * 0.985m, 2) : null,
                RiskLevel = status == PaymentStatus.Review ? 1 : 0, RiskTitle = status == PaymentStatus.Review ? "Amount mismatch, manual check needed" : null, CallbackCount = status == PaymentStatus.Pending ? 0 : 1
            };
            context.Payments.Add(p);
            pays.Add((p, steps));
            return p;
        }

        var init = LedgerEntryType.Initiated; var val = LedgerEntryType.Validated; var paidE = LedgerEntryType.Paid;
        Pay(u.Customer, PaymentPurposeType.Deposit, b4.Id, b4.DepositAmount, PaymentStatus.Paid, PaymentMethod.SslCommerz, "Booking deposit BK-DEMO-0004", today.AddDays(-9), null, "VISA-Dutch Bangla", init, val, paidE);
        Pay(u.Customer2, PaymentPurposeType.Deposit, b2.Id, b2.DepositAmount, PaymentStatus.Paid, PaymentMethod.BankTransfer, "Down payment BK-DEMO-0002", today.AddMonths(-5), null, null, init, LedgerEntryType.ManualConfirmed);
        for (var i = 0; i < 3; i++)
            Pay(u.Customer2, PaymentPurposeType.Installment, inst[i].Id, 280000m, PaymentStatus.Paid, PaymentMethod.SslCommerz, $"Instalment {i + 1} BK-DEMO-0002", inst[i].DueDate.AddDays(-1), null, i == 1 ? "bKash" : "MASTER-City Bank", init, val, paidE);
        Pay(u.Customer3, PaymentPurposeType.Full, b3.Id, b3.TotalPrice, PaymentStatus.Paid, PaymentMethod.BankTransfer, "Full payment BK-DEMO-0003", today.AddDays(-41), null, null, init, LedgerEntryType.ManualConfirmed);
        for (var i = 0; i < 4; i++)
            Pay(u.Customer2, PaymentPurposeType.Rent, invoices[i].Id, invoices[i].Amount, PaymentStatus.Paid, PaymentMethod.SslCommerz, $"Rent {invoices[i].PeriodStart:MMM yyyy}", invoices[i].DueDate.AddDays(-1), null, i % 2 == 0 ? "Nagad" : "bKash", init, val, paidE);
        Pay(u.Customer2, PaymentPurposeType.Rent, invoices[4].Id, invoices[4].Amount, PaymentStatus.Failed, PaymentMethod.SslCommerz, $"Rent {invoices[4].PeriodStart:MMM yyyy}", invoices[4].DueDate.AddDays(2), "Insufficient funds", null, init, LedgerEntryType.Failed);
        if (b1 != null)
        {
            Pay(customer, PaymentPurposeType.Full, b1.Id, b1.TotalPrice, PaymentStatus.Pending, PaymentMethod.SslCommerz, "Full payment BK-DEMO-0001", now.AddMinutes(-20), null, null, init);
            Pay(customer, PaymentPurposeType.Full, b1.Id, b1.TotalPrice, PaymentStatus.Expired, PaymentMethod.SslCommerz, "Full payment BK-DEMO-0001 (expired session)", today.AddDays(-3), null, null, init, LedgerEntryType.Expired);
            Pay(customer, PaymentPurposeType.Deposit, b1.Id, 1250000m, PaymentStatus.Cancelled, PaymentMethod.SslCommerz, "Deposit BK-DEMO-0001 (cancelled by customer)", today.AddDays(-4), null, null, init, LedgerEntryType.Cancelled);
        }
        var review = Pay(u.Customer2, PaymentPurposeType.Installment, inst[3].Id, 282800m, PaymentStatus.Review, PaymentMethod.BankTransfer, "Instalment 4 BK-DEMO-0002 (bank transfer)", today.AddDays(-1), null, null, init, LedgerEntryType.ReviewFlagged);
        var refunded = Pay(u.Customer2, PaymentPurposeType.Deposit, b5.Id, b5.DepositAmount, PaymentStatus.Refunded, PaymentMethod.SslCommerz, "Booking deposit BK-DEMO-0005", today.AddDays(-24), null, "VISA-BRAC Bank", init, val, paidE, LedgerEntryType.Refunded);
        await context.SaveChangesAsync();

        foreach (var (p, steps) in pays)
        {
            var t = p.CreatedAt;
            foreach (var s in steps)
            {
                t = t.AddMinutes(1);
                context.PaymentLedgerEntries.Add(new PaymentLedgerEntry
                {
                    PaymentId = p.Id, TranId = p.TranId, CreatedAt = t, EntryType = s, Currency = "BDT", UserId = p.UserId, PurposeType = p.PurposeType, PurposeRefId = p.PurposeRefId,
                    Amount = p.Amount, Note = "Demo data",
                    Direction = s switch { LedgerEntryType.Paid or LedgerEntryType.ManualConfirmed => LedgerDirection.Credit, LedgerEntryType.Refunded => LedgerDirection.Debit, _ => LedgerDirection.None }
                });
            }
        }
        context.PaymentRefunds.Add(new PaymentRefund { PaymentId = refunded.Id, Amount = refunded.Amount, Currency = "BDT", Reason = "Booking cancelled within the cooling-off period.", Status = RefundStatus.Completed, ProcessedAt = today.AddDays(-12), GatewayRefundRef = "DEMO-REFUND-0001" });
        context.BankTransferRecords.AddRange(
            new BankTransferRecord { PaymentId = review.Id, UserId = u.Customer2.Id, PurposeType = PaymentPurposeType.Installment, PurposeRefId = inst[3].Id, Amount = 282800m, Currency = "BDT", BankName = "Eastern Bank", SenderName = "Sabrina Rahman", ReferenceNo = "EBL-4471920", TransferDate = today.AddDays(-1), Status = BankTransferStatus.Submitted, Notes = "Transferred this morning, receipt attached." },
            new BankTransferRecord { PaymentId = pays.First(x => x.Pay.PurposeRefId == b3.Id && x.Pay.PurposeType == PaymentPurposeType.Full).Pay.Id, UserId = u.Customer3.Id, PurposeType = PaymentPurposeType.Full, PurposeRefId = b3.Id, Amount = b3.TotalPrice, Currency = "BDT", BankName = "Islami Bank", SenderName = "Mahmudul Karim", ReferenceNo = "IBBL-902331", TransferDate = today.AddDays(-41), Status = BankTransferStatus.Confirmed, ReviewedAt = today.AddDays(-40), ReviewNote = "Matched with bank statement." });
        await context.SaveChangesAsync();
    }

    private static async Task SeedDemoServiceRequestsAsync(ApplicationDbContext context, DemoUsers u)
    {
        if (await context.ServiceRequests.IgnoreQueryFilters().AnyAsync(r => r.ReferenceNo == "SR-DEMO-0001")) return;
        var items = await context.ServiceItems.IgnoreQueryFilters().ToDictionaryAsync(i => i.Slug, i => i);
        var now = DateTime.UtcNow;
        var propId = await context.Properties.IgnoreQueryFilters().Where(p => p.Slug == "bashundhara-flat-for-rent").Select(p => (int?)p.Id).FirstOrDefaultAsync();
        var seq = 0;
        ServiceRequest? Req(string slug, ApplicationUser who, ServiceRequestStatus status, string address, string notes, int ageDays, decimal? quoted = null, decimal? final = null, bool provider = false, bool isPaid = false)
        {
            seq++;
            if (!items.TryGetValue(slug, out var item)) return null;
            var r = new ServiceRequest
            {
                ReferenceNo = $"SR-DEMO-{seq:D4}", ServiceItemId = item.Id, UserId = who.Id, ContactName = $"{who.FirstName} {who.LastName}", ContactPhone = who.PhoneNumber ?? "01700000000",
                ContactEmail = who.Email, Address = address, Notes = notes, Status = status, QuotedAmount = quoted, FinalAmount = final, Currency = "BDT", IsPaid = isPaid, PropertyId = propId,
                PreferredDate = now.AddDays(3 - ageDays), CreatedAt = now.AddDays(-ageDays),
                AssignedProviderUserId = provider ? u.Provider.Id : null, AssignedAt = provider ? now.AddDays(-ageDays + 1) : null,
                CompletedAt = status == ServiceRequestStatus.Completed ? now.AddDays(-ageDays + 2) : null,
                ProviderNotes = provider ? "Visit scheduled with the tenant." : null
            };
            context.ServiceRequests.Add(r);
            return r;
        }

        Req("ac-general-service", u.Customer, ServiceRequestStatus.New, "House 12, Road 11, Banani, Dhaka", "Two split ACs in the bedrooms.", 0);
        Req("deed-verification", u.Customer3, ServiceRequestStatus.Quoted, "Nasirabad, Chattogram", "Plot deed to be checked before purchase.", 2, quoted: 12000m);
        Req("leak-repair", u.Customer2, ServiceRequestStatus.Confirmed, "Block B, Bashundhara R/A, Dhaka", "Kitchen sink leak.", 3, quoted: 1800m);
        Req("electrical-inspection", u.Customer, ServiceRequestStatus.Assigned, "Road 90, Gulshan 2, Dhaka", "Annual safety inspection.", 4, quoted: 2000m, provider: true);
        Req("home-deep-cleaning", u.Customer2, ServiceRequestStatus.InProgress, "Block B, Bashundhara R/A, Dhaka", "Move-in deep clean.", 5, quoted: 6500m, provider: true);
        var done = Req("ac-repair", u.Customer, ServiceRequestStatus.Completed, "Road 90, Gulshan 2, Dhaka", "AC not cooling.", 12, quoted: 2500m, final: 2500m, provider: true, isPaid: true);
        Req("general-pest-control", u.Customer3, ServiceRequestStatus.Cancelled, "Khulshi, Chattogram", "Customer postponed.", 9, quoted: 3200m);
        Req("termite-treatment", u.Customer2, ServiceRequestStatus.Rejected, "Mirpur 10, Dhaka", "Outside the current service area.", 15);
        await context.SaveChangesAsync();

        if (done != null && done.Id > 0)
        {
            var pay = new Payment
            {
                TranId = "DEMO-PAY-SR0001", PurposeType = PaymentPurposeType.Service, PurposeRefId = done.Id, UserId = u.Customer.Id, Amount = 2500m, Currency = "BDT", Status = PaymentStatus.Paid,
                Method = PaymentMethod.SslCommerz, Description = "Service SR-DEMO-0006", CustomerName = "Demo Customer", CustomerEmail = DemoCustomerEmail, CustomerPhone = "01700000000",
                CreatedAt = now.AddDays(-10), PaidAt = now.AddDays(-10).AddMinutes(2), GatewayStatus = "VALID", CardType = "bKash", ValId = "DEMOVALSR1", BankTranId = "DEMOBANKSR1", StoreAmount = 2462.5m, CallbackCount = 1
            };
            context.Payments.Add(pay);
            await context.SaveChangesAsync();
            done.PaymentId = pay.Id;
            context.PaymentLedgerEntries.AddRange(
                new PaymentLedgerEntry { PaymentId = pay.Id, TranId = pay.TranId, EntryType = LedgerEntryType.Initiated, Direction = LedgerDirection.None, Amount = 2500m, Currency = "BDT", UserId = u.Customer.Id, PurposeType = PaymentPurposeType.Service, PurposeRefId = done.Id, CreatedAt = pay.CreatedAt },
                new PaymentLedgerEntry { PaymentId = pay.Id, TranId = pay.TranId, EntryType = LedgerEntryType.Paid, Direction = LedgerDirection.Credit, Amount = 2500m, Currency = "BDT", UserId = u.Customer.Id, PurposeType = PaymentPurposeType.Service, PurposeRefId = done.Id, CreatedAt = pay.PaidAt!.Value });
            await context.SaveChangesAsync();
        }
    }
}
