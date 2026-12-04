using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Rent;
using BakkahHolding.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace BakkahHolding.Tests;

public class RentModuleTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public RentModuleTests(BakkahWebFactory factory)
    {
        _factory = factory;
        factory.SeedAsync().GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------------ fakes (other modules are not needed here)

    private sealed class FakeBooking : IBookingService
    {
        public List<int> Recomputed { get; } = new();
        public Task RecomputePropertyStatusAsync(int propertyId, CancellationToken ct = default) { Recomputed.Add(propertyId); return Task.CompletedTask; }
        public Task<BookingResult> CreateAsync(CreateBookingRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PaymentSessionResult> StartPaymentAsync(int bookingId, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Booking?> GetAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Booking?> GetForUserAsync(int id, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Booking>> ListForUserAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PagedList<Booking>> SearchAsync(BookingSearch search, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BookingResult> CancelAsync(int bookingId, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BookingResult> CompleteAsync(int bookingId, string adminUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> ExpireStaleAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeLedger : IPaymentLedgerService
    {
        public List<PaymentLedgerEntry> Entries { get; } = new();
        public Task AppendAsync(PaymentLedgerEntry entry, CancellationToken ct = default) { Entries.Add(entry); return Task.CompletedTask; }
        public Task<IReadOnlyList<PaymentLedgerEntry>> ForPaymentAsync(int paymentId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PagedList<PaymentLedgerEntry>> SearchAsync(DateTime? from, DateTime? to, LedgerEntryType? type, int page = 1, int pageSize = 50, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakePayments : IPaymentService
    {
        public CreatePaymentRequest? LastRequest { get; private set; }
        public Task<PaymentSessionResult> CreateSessionAsync(CreatePaymentRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            return Task.FromResult(new PaymentSessionResult(true, 1, "T1", "https://example.test/pay", null));
        }
        public Task<ConfirmPaymentResult> ConfirmPaymentAsync(string tranId, GatewayCallback? callback = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ConfirmPaymentResult> MarkNotCompletedAsync(string tranId, PaymentStatus status, string? reason, GatewayCallback? callback = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ConfirmPaymentResult> QueryAsync(string tranId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> ReconcilePendingAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Payment?> GetAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Payment?> GetByTranIdAsync(string tranId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Payment?> GetForUserAsync(int id, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PagedList<PaymentListItem>> SearchAsync(PaymentSearch search, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GatewayTestResult> TestConnectionAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PaymentRefund> RecordRefundAsync(int paymentId, decimal amount, string? reason, string actorUserId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeEmail : IEmailService
    {
        public Task<bool> SendEmailAsync(string to, string subject, string body, bool isHtml = true) => Task.FromResult(true);
        public Task<bool> SendThreadedEmailAsync(string to, string subject, string htmlBody, string messageId, IReadOnlyList<string>? references = null) => Task.FromResult(true);
        public Task<string?> GetFromEmailAsync() => Task.FromResult<string?>(null);
        public Task<bool> SendPasswordResetEmailAsync(string to, string userName, string resetLink) => Task.FromResult(true);
        public Task<bool> SendWelcomeEmailAsync(string to, string userName) => Task.FromResult(true);
        public Task<bool> SendContactFormEmailAsync(string fromName, string fromEmail, string subject, string message) => Task.FromResult(true);
        public Task<bool> SendVerificationEmailAsync(string to, string userName, string resetLink) => Task.FromResult(true);
        public Task<string?> TestSmtpConnectionAsync() => Task.FromResult<string?>(null);
        public Task<bool> IsSmtpConfiguredAsync() => Task.FromResult(false);
    }

    private sealed record Ctx(IServiceScope Scope, ApplicationDbContext Db, RentInvoiceService Invoices, LeaseService Leases,
        FakeBooking Booking, FakeLedger Ledger, FakePayments Payments) : IDisposable
    {
        public void Dispose() => Scope.Dispose();
    }

    private Ctx NewContext()
    {
        var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var settings = sp.GetRequiredService<ISiteSettings>();
        var audit = sp.GetRequiredService<IAuditLogService>();
        var l = sp.GetRequiredService<ILocalizer>();
        var booking = new FakeBooking();
        var ledger = new FakeLedger();
        var payments = new FakePayments();
        var invoices = new RentInvoiceService(db, settings, payments, ledger, new FakeEmail(), booking, audit, l,
            NullLogger<RentInvoiceService>.Instance);
        var leases = new LeaseService(db, booking, settings, audit, l);
        return new Ctx(scope, db, invoices, leases, booking, ledger, payments);
    }

    private static async Task<(string UserId, Property Property)> SeedPartiesAsync(ApplicationDbContext db, PropertyStatus status = PropertyStatus.Available)
    {
        var id = Guid.NewGuid().ToString("N");
        db.Users.Add(new ApplicationUser { Id = id, UserName = id + "@t.test", NormalizedUserName = id.ToUpperInvariant() + "@T.TEST", Email = id + "@t.test", NormalizedEmail = id.ToUpperInvariant() + "@T.TEST", FirstName = "Rent", LastName = "Tenant" });
        var property = new Property { Title = "Rent test flat " + id[..6], Status = status, IsActive = true };
        db.Properties.Add(property);
        await db.SaveChangesAsync();
        return (id, property);
    }

    private static Task<Lease> ActiveLeaseAsync(Ctx c, string userId, int propertyId, DateTime start, int dueDay = 5,
        int? grace = 3, decimal? fixedFee = 100m, decimal? percent = 10m)
    {
        var lease = new Lease
        {
            PropertyId = propertyId, TenantUserId = userId, StartDate = start, MonthlyRent = 1000m, SecurityDeposit = 2000m,
            DueDay = dueDay, GraceDaysOverride = grace, LateFeeFixedOverride = fixedFee, LateFeePercentOverride = percent,
            Status = LeaseStatus.Active
        };
        c.Db.Leases.Add(lease);
        return c.Db.SaveChangesAsync().ContinueWith(_ => lease);
    }

    // ------------------------------------------------------------------ tests

    [Fact]
    public void Rent_i18n_files_have_identical_keys()
    {
        static HashSet<string> Keys(string lang) =>
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "rent.json")))!.Keys.ToHashSet();
        var en = Keys("en");
        var bn = Keys("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
        Assert.All(en, k => Assert.StartsWith("rent.", k));
    }

    [Fact]
    public async Task Invoice_generation_is_idempotent_and_catches_up_missed_months()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2026, 1, 1));

        await c.Invoices.GenerateDueInvoicesAsync(new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc));
        await c.Invoices.GenerateDueInvoicesAsync(new DateTime(2026, 3, 20, 8, 0, 0, DateTimeKind.Utc));
        var first = await c.Db.RentInvoices.Where(i => i.LeaseId == lease.Id).ToListAsync();
        Assert.Single(first);
        Assert.Equal(new DateTime(2026, 3, 1), first[0].PeriodStart);
        Assert.Equal(new DateTime(2026, 3, 10), first[0].DueDate); // first invoice never starts overdue
        Assert.Equal(1000m, first[0].Amount);

        // service "down" for April and May: June run creates the missed months too
        await c.Invoices.GenerateDueInvoicesAsync(new DateTime(2026, 6, 2, 8, 0, 0, DateTimeKind.Utc));
        var all = await c.Db.RentInvoices.Where(i => i.LeaseId == lease.Id).OrderBy(i => i.PeriodStart).ToListAsync();
        Assert.Equal(new[] { 3, 4, 5, 6 }, all.Select(i => i.PeriodStart.Month).ToArray());
        Assert.Equal(all.Count, all.Select(i => i.InvoiceNo).Distinct().Count());
        Assert.Equal(new DateTime(2026, 5, 5), all[2].DueDate);
    }

    [Fact]
    public async Task Late_fee_applies_only_after_grace_once_and_marks_overdue()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2026, 1, 1), dueDay: 5, grace: 3, fixedFee: 100m, percent: 10m);
        var invoice = new RentInvoice
        {
            InvoiceNo = "RI-T-" + Guid.NewGuid().ToString("N")[..8], LeaseId = lease.Id, PeriodStart = new DateTime(2026, 2, 1),
            PeriodEnd = new DateTime(2026, 2, 28), DueDate = new DateTime(2026, 2, 5), Amount = 1000m
        };
        c.Db.RentInvoices.Add(invoice);
        await c.Db.SaveChangesAsync();

        var inGrace = c.Invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 8));
        Assert.True(inGrace.InGrace);
        Assert.Equal(0m, inGrace.Fee);

        var after = c.Invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 9));
        Assert.False(after.InGrace);
        Assert.Equal(200m, after.Fee); // 100 fixed + 10% of 1000

        await c.Invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 9));
        await c.Invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 20));
        var stored = await c.Db.RentInvoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id);
        Assert.Equal(200m, stored.LateFee); // charged once
        Assert.Equal(RentInvoiceStatus.Overdue, stored.Status);
        Assert.Equal(1200m, stored.OutstandingAmount);
        Assert.Single(c.Ledger.Entries, e => e.PurposeRefId == invoice.Id);
    }

    [Fact]
    public async Task Default_rule_is_zero_late_fee_when_no_override_and_no_site_setting()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2026, 1, 1), grace: null, fixedFee: null, percent: null);
        var invoice = new RentInvoice { InvoiceNo = "RI-Z-" + Guid.NewGuid().ToString("N")[..8], LeaseId = lease.Id, DueDate = new DateTime(2026, 2, 5), Amount = 1000m };
        var result = c.Invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 4, 1));
        Assert.Equal(0m, result.Fee);
    }

    [Fact]
    public async Task Settlement_is_idempotent_supports_partial_payments_and_completes_the_invoice()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2026, 1, 1));
        var invoice = new RentInvoice
        {
            InvoiceNo = "RI-S-" + Guid.NewGuid().ToString("N")[..8], LeaseId = lease.Id, PeriodStart = DateTime.UtcNow.Date.AddDays(1),
            PeriodEnd = DateTime.UtcNow.Date.AddDays(30), DueDate = DateTime.UtcNow.Date.AddDays(10), Amount = 1000m
        };
        c.Db.RentInvoices.Add(invoice);
        var p1 = new Payment { TranId = "TR-" + Guid.NewGuid().ToString("N"), PurposeType = PaymentPurposeType.Rent, PurposeRefId = 0, UserId = user, Amount = 400m, Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow };
        await c.Db.SaveChangesAsync();
        p1.PurposeRefId = invoice.Id;
        c.Db.Payments.Add(p1);
        await c.Db.SaveChangesAsync();

        var handler = new RentSettlementHandler(new RentSettlementService(c.Db, _factory.Services.CreateScope().ServiceProvider.GetRequiredService<ISiteSettings>()));
        var s1 = new PaymentSettlement(p1.Id, p1.TranId, PaymentPurposeType.Rent, invoice.Id, 400m, "BDT", user, PaymentStatus.Paid);
        await handler.HandleAsync(s1);
        await handler.HandleAsync(s1); // repeated notification (redirect + IPN + reconciliation)

        var stored = await c.Db.RentInvoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id);
        Assert.Equal(400m, stored.PaidAmount);
        Assert.Equal(RentInvoiceStatus.PartiallyPaid, stored.Status);

        var p2 = new Payment { TranId = "TR-" + Guid.NewGuid().ToString("N"), PurposeType = PaymentPurposeType.Rent, PurposeRefId = invoice.Id, UserId = user, Amount = 600m, Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow };
        c.Db.Payments.Add(p2);
        await c.Db.SaveChangesAsync();
        await handler.HandleAsync(new PaymentSettlement(p2.Id, p2.TranId, PaymentPurposeType.Rent, invoice.Id, 600m, "BDT", user, PaymentStatus.Paid));

        stored = await c.Db.RentInvoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id);
        Assert.Equal(1000m, stored.PaidAmount);
        Assert.Equal(RentInvoiceStatus.Paid, stored.Status);
        Assert.NotNull(stored.PaidAt);
        Assert.Equal(0m, stored.OutstandingAmount);
    }

    [Fact]
    public async Task Tenant_cannot_read_or_pay_someone_elses_invoice()
    {
        using var c = NewContext();
        var (owner, property) = await SeedPartiesAsync(c.Db);
        var (stranger, _) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, owner, property.Id, new DateTime(2026, 1, 1));
        var invoice = new RentInvoice { InvoiceNo = "RI-O-" + Guid.NewGuid().ToString("N")[..8], LeaseId = lease.Id, PeriodStart = new DateTime(2099, 1, 1), PeriodEnd = new DateTime(2099, 1, 31), DueDate = new DateTime(2099, 1, 5), Amount = 1000m };
        c.Db.RentInvoices.Add(invoice);
        await c.Db.SaveChangesAsync();

        Assert.NotNull(await c.Invoices.GetForTenantAsync(invoice.Id, owner));
        Assert.Null(await c.Invoices.GetForTenantAsync(invoice.Id, stranger));
        Assert.Null(await c.Leases.GetForTenantAsync(lease.Id, stranger));

        var attempt = await c.Invoices.PayInvoiceAsync(invoice.Id, stranger, null);
        Assert.False(attempt.Success);
        Assert.Null(c.Payments.LastRequest); // never reached the gateway

        // the owner is refused a bigger amount than the balance, and an unconfigured gateway falls back to bank transfer
        var tooMuch = await c.Invoices.PayInvoiceAsync(invoice.Id, owner, 5000m);
        Assert.False(tooMuch.Success);
        Assert.False(tooMuch.ExceedsGatewayCap);
        var noGateway = await c.Invoices.PayInvoiceAsync(invoice.Id, owner, 500m);
        Assert.False(noGateway.Success);
        Assert.True(noGateway.ExceedsGatewayCap);
    }

    [Fact]
    public async Task Lease_lifecycle_recomputes_property_status_and_blocks_double_leasing()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);

        var create = await c.Leases.CreateAsync(new CreateLeaseRequest(property.Id, user, new DateTime(2026, 1, 1), null, 1500m, 3000m, 5));
        Assert.True(create.Success, create.Error);
        Assert.Equal(LeaseStatus.Draft, create.Lease!.Status);
        Assert.Empty(c.Booking.Recomputed);

        var bad = await c.Leases.CreateAsync(new CreateLeaseRequest(property.Id, user, new DateTime(2026, 1, 1), null, 0m, 0m, 5));
        Assert.False(bad.Success);
        var badDay = await c.Leases.CreateAsync(new CreateLeaseRequest(property.Id, user, new DateTime(2026, 1, 1), null, 1000m, 0m, 31));
        Assert.False(badDay.Success);

        var activated = await c.Leases.ActivateAsync(create.Lease.Id, "admin");
        Assert.True(activated.Success, activated.Error);
        Assert.Contains(property.Id, c.Booking.Recomputed);

        var second = await c.Leases.CreateAsync(new CreateLeaseRequest(property.Id, user, new DateTime(2026, 1, 1), null, 1500m, 0m, 5));
        Assert.False(second.Success); // property already has an active lease

        c.Booking.Recomputed.Clear();
        var ended = await c.Leases.EndAsync(create.Lease.Id, "admin", terminated: true);
        Assert.True(ended.Success);
        Assert.Equal(LeaseStatus.Terminated, ended.Lease!.Status);
        Assert.Contains(property.Id, c.Booking.Recomputed);
        Assert.False((await c.Leases.EndAsync(create.Lease.Id, "admin", true)).Success);
    }

    [Fact]
    public async Task Voiding_an_invoice_with_payments_is_refused()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2026, 1, 1));
        var invoice = new RentInvoice { InvoiceNo = "RI-V-" + Guid.NewGuid().ToString("N")[..8], LeaseId = lease.Id, PeriodStart = new DateTime(2099, 2, 1), PeriodEnd = new DateTime(2099, 2, 28), DueDate = new DateTime(2099, 2, 5), Amount = 1000m, PaidAmount = 100m, Status = RentInvoiceStatus.PartiallyPaid };
        c.Db.RentInvoices.Add(invoice);
        await c.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => c.Invoices.VoidAsync(invoice.Id, "admin"));
    }

    [Fact]
    public async Task Expired_leases_end_automatically_and_release_the_property()
    {
        using var c = NewContext();
        var (user, property) = await SeedPartiesAsync(c.Db);
        var lease = await ActiveLeaseAsync(c, user, property.Id, new DateTime(2025, 1, 1));
        lease.EndDate = new DateTime(2025, 12, 31);
        await c.Db.SaveChangesAsync();

        var count = await c.Invoices.EndExpiredLeasesAsync(new DateTime(2026, 1, 2));
        Assert.True(count >= 1);
        var stored = await c.Db.Leases.AsNoTracking().FirstAsync(l => l.Id == lease.Id);
        Assert.Equal(LeaseStatus.Ended, stored.Status);
        Assert.Contains(property.Id, c.Booking.Recomputed);
    }
}
