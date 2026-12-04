using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Tests;

/// <summary>T3: leases, monthly rent invoices, late fees, partial payments and tenant isolation (real services, EF InMemory).</summary>
public class T3RentTests
{
    private static DateTime Utc(int y, int m, int d) => new(y, m, d, 8, 0, 0, DateTimeKind.Utc);

    // ------------------------------------------------------------------ generation

    [Fact]
    public async Task Generation_creates_one_invoice_per_active_lease_and_month_and_skips_everything_else()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");

        async Task<Lease> LeaseAsync(LeaseStatus status, DateTime start, DateTime? end = null, int dueDay = 5) =>
            await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, status, start, 1000m, dueDay, end);

        var l1 = await LeaseAsync(LeaseStatus.Active, new DateTime(2026, 1, 1));
        var l2 = await LeaseAsync(LeaseStatus.Active, new DateTime(2026, 2, 15), dueDay: 10);
        var draft = await LeaseAsync(LeaseStatus.Draft, new DateTime(2026, 1, 1));
        var ended = await LeaseAsync(LeaseStatus.Ended, new DateTime(2026, 1, 1));
        var terminated = await LeaseAsync(LeaseStatus.Terminated, new DateTime(2026, 1, 1));
        var expiredBefore = await LeaseAsync(LeaseStatus.Active, new DateTime(2025, 6, 1), new DateTime(2026, 2, 28));
        var startsLater = await LeaseAsync(LeaseStatus.Active, new DateTime(2026, 4, 1));

        Assert.Equal(2, await invoices.GenerateDueInvoicesAsync(Utc(2026, 3, 10)));
        // running again, on the same or a later day of the same month, creates nothing
        Assert.Equal(0, await invoices.GenerateDueInvoicesAsync(Utc(2026, 3, 10)));
        Assert.Equal(0, await invoices.GenerateDueInvoicesAsync(Utc(2026, 3, 31)));

        var all = await env.Db.RentInvoices.AsNoTracking().ToListAsync();
        Assert.Equal(new[] { l1.Id, l2.Id }.OrderBy(x => x), all.Select(i => i.LeaseId).OrderBy(x => x));
        Assert.DoesNotContain(all, i => new[] { draft.Id, ended.Id, terminated.Id, expiredBefore.Id, startsLater.Id }.Contains(i.LeaseId));
        Assert.All(all, i => Assert.Equal(new DateTime(2026, 3, 1), i.PeriodStart));
        Assert.All(all, i => Assert.Equal(new DateTime(2026, 3, 31), i.PeriodEnd));
        Assert.All(all, i => Assert.Equal(1000m, i.Amount));
        Assert.All(all, i => Assert.Equal(RentInvoiceStatus.Unpaid, i.Status));
        Assert.Equal(2, all.Select(i => i.InvoiceNo).Distinct().Count());

        // next month: the lease that starts on 1 April joins, the others get exactly one more each
        Assert.Equal(3, await invoices.GenerateDueInvoicesAsync(Utc(2026, 4, 2)));
        Assert.Equal(0, await invoices.GenerateDueInvoicesAsync(Utc(2026, 4, 2)));
        Assert.Equal(5, await env.Db.RentInvoices.CountAsync());
        var perLease = await env.Db.RentInvoices.GroupBy(i => new { i.LeaseId, i.PeriodStart }).Select(g => g.Count()).ToListAsync();
        Assert.All(perLease, c => Assert.Equal(1, c));
    }

    [Fact]
    public async Task First_invoice_is_never_born_overdue_and_due_day_is_clamped_to_28()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var early = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1), dueDay: 5);
        var late = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1), dueDay: 30);

        Assert.Equal(2, await invoices.GenerateDueInvoicesAsync(Utc(2026, 3, 10)));
        var a = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.LeaseId == early.Id);
        var b = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.LeaseId == late.Id);
        Assert.Equal(new DateTime(2026, 3, 10), a.DueDate);   // 5 March is already past: fresh due date
        Assert.Equal(new DateTime(2026, 3, 28), b.DueDate);   // 30 is clamped to 28
    }

    [Fact]
    public async Task Generation_catches_up_missed_months_without_duplicates()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));

        Assert.Equal(1, await invoices.GenerateDueInvoicesAsync(Utc(2026, 1, 20)));
        Assert.Equal(3, await invoices.GenerateDueInvoicesAsync(Utc(2026, 4, 1)));   // Feb, Mar, Apr
        var months = (await invoices.ListForLeaseAsync(lease.Id)).Select(i => i.PeriodStart.Month).OrderBy(m => m).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 4 }, months);
        Assert.Equal(4, (await invoices.ListForLeaseAsync(lease.Id)).Select(i => i.InvoiceNo).Distinct().Count());
    }

    [Fact]
    public async Task Generation_stops_after_the_lease_end_date()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active,
            new DateTime(2026, 1, 1), end: new DateTime(2026, 2, 28));

        Assert.Equal(1, await invoices.GenerateDueInvoicesAsync(Utc(2026, 1, 3)));
        Assert.Equal(1, await invoices.GenerateDueInvoicesAsync(Utc(2026, 2, 3)));
        Assert.Equal(0, await invoices.GenerateDueInvoicesAsync(Utc(2026, 3, 3)));
        Assert.Equal(2, (await invoices.ListForLeaseAsync(lease.Id)).Count);
    }

    // ------------------------------------------------------------------ late fee

    [Fact]
    public async Task Late_fee_is_zero_inside_grace_including_the_last_grace_day_and_charged_after_it()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1),
            grace: 3, fixedFee: 100m, percent: 10m);
        var invoice = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 2, 5));

        Assert.Equal(0m, invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 1)).Fee);   // before due
        var onDue = invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 5));
        Assert.True(onDue.InGrace);
        Assert.Equal(0, onDue.DaysLate);
        // "Today" is the Dhaka calendar date: 17:59 UTC on the 8th is still 23:59 on the 8th in Dhaka (UTC+6).
        var lastGraceDay = invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 8, 17, 59, 0));
        Assert.True(lastGraceDay.InGrace);
        Assert.Equal(0m, lastGraceDay.Fee);
        var after = invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 9));
        Assert.False(after.InGrace);
        Assert.Equal(4, after.DaysLate);
        Assert.Equal(200m, after.Fee);   // 100 fixed + 10% of 1000

        // 18:00 UTC on the 8th is already midnight on the 9th in Dhaka: the grace period is over for the tenant.
        var dhakaMidnight = invoices.CalculateLateFee(invoice, lease, new DateTime(2026, 2, 8, 18, 0, 0));
        Assert.False(dhakaMidnight.InGrace);
    }

    [Fact]
    public async Task Late_fee_percent_is_rounded_and_negative_overrides_are_treated_as_zero()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1),
            grace: 0, fixedFee: 0m, percent: 10m);
        var odd = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 2, 5), 333.33m);
        Assert.Equal(33.33m, invoices.CalculateLateFee(odd, lease, new DateTime(2026, 2, 6)).Fee);

        lease.LateFeeFixedOverride = -50m;
        lease.LateFeePercentOverride = -5m;
        lease.GraceDaysOverride = -3;
        var neg = invoices.CalculateLateFee(odd, lease, new DateTime(2026, 2, 6));
        Assert.Equal(0m, neg.Fee);
    }

    [Fact]
    public async Task Default_rule_is_zero_fee_but_the_invoice_still_turns_overdue_after_the_due_date()
    {
        using var env = await T3Env.CreateAsync();   // grace 0, fee 0
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var invoice = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 2, 5));

        Assert.Equal(0, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 5)));   // due today: nothing yet
        Assert.Equal(1, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 6)));
        env.Db.ChangeTracker.Clear();
        var stored = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(RentInvoiceStatus.Overdue, stored.Status);
        Assert.Equal(0m, stored.LateFee);
        Assert.Equal(1000m, stored.OutstandingAmount);
        Assert.Equal(0, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 7)));   // stable
    }

    [Fact]
    public async Task Site_wide_late_fee_and_grace_apply_when_the_lease_has_no_override_and_fee_is_charged_once()
    {
        using var env = await T3Env.CreateAsync(lateFixed: "50", latePercent: "0", graceDays: 2);
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var invoice = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 2, 5));

        Assert.Equal(0, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 7)));   // day 2 = still grace
        Assert.Equal(1, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 8)));
        Assert.Equal(0, await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 20)));
        env.Db.ChangeTracker.Clear();
        var stored = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(50m, stored.LateFee);
        Assert.Equal(1050m, stored.OutstandingAmount);
        Assert.Equal(RentInvoiceStatus.Overdue, stored.Status);
        Assert.Equal(1, await env.Db.PaymentLedgerEntries.CountAsync(e => e.PurposeType == PaymentPurposeType.Rent && e.PurposeRefId == invoice.Id));
    }

    [Fact]
    public async Task Late_fee_job_ignores_paid_void_and_not_yet_due_invoices_and_charges_partially_paid_ones()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1),
            grace: 0, fixedFee: 25m, percent: 0m);

        var paid = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 1, 5));
        paid.PaidAmount = 1000m; paid.Status = RentInvoiceStatus.Paid; paid.PaidAt = new DateTime(2026, 1, 4);
        var voided = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 2, 5));
        voided.Status = RentInvoiceStatus.Void;
        var future = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 6, 5));
        var partial = await env.NewInvoiceAsync(lease.Id, new DateTime(2026, 3, 5));
        partial.PaidAmount = 400m; partial.Status = RentInvoiceStatus.PartiallyPaid;
        await env.Db.SaveChangesAsync();

        Assert.Equal(1, await invoices.ApplyLateFeesAsync(new DateTime(2026, 3, 20)));
        env.Db.ChangeTracker.Clear();
        var rows = await env.Db.RentInvoices.AsNoTracking().ToDictionaryAsync(i => i.Id);
        Assert.Equal(RentInvoiceStatus.Paid, rows[paid.Id].Status);
        Assert.Equal(0m, rows[paid.Id].LateFee);
        Assert.Equal(RentInvoiceStatus.Void, rows[voided.Id].Status);
        Assert.Equal(0m, rows[voided.Id].LateFee);
        Assert.Equal(RentInvoiceStatus.Unpaid, rows[future.Id].Status);
        Assert.Equal(RentInvoiceStatus.Overdue, rows[partial.Id].Status);
        Assert.Equal(25m, rows[partial.Id].LateFee);
        Assert.Equal(625m, rows[partial.Id].OutstandingAmount);
    }

    [Fact]
    public async Task Lease_grace_override_wins_over_the_site_setting()
    {
        using var env = await T3Env.CreateAsync(lateFixed: "10", graceDays: 10);
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var strict = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1), grace: 0, fixedFee: 20m, percent: 0m);
        var site = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var a = await env.NewInvoiceAsync(strict.Id, new DateTime(2026, 2, 5));
        var b = await env.NewInvoiceAsync(site.Id, new DateTime(2026, 2, 5));

        await invoices.ApplyLateFeesAsync(new DateTime(2026, 2, 8));
        env.Db.ChangeTracker.Clear();
        Assert.Equal(20m, (await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == a.Id)).LateFee);
        var inGrace = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == b.Id);
        Assert.Equal(0m, inGrace.LateFee);
        Assert.Equal(RentInvoiceStatus.Unpaid, inGrace.Status);
    }

    // ------------------------------------------------------------------ payments

    [Fact]
    public async Task Partial_payments_accumulate_per_invoice_and_never_leak_into_other_invoices()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var older = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(10));
        var newer = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(45));

        var first = await env.SettleAsync(PaymentPurposeType.Rent, older.Id, 300m, tenant);
        await env.NotifyAsync(first, PaymentStatus.Paid);   // repeated notification (redirect + IPN + reconciliation)
        await env.SettleAsync(PaymentPurposeType.Rent, older.Id, 300m, tenant);

        env.Db.ChangeTracker.Clear();
        var o = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == older.Id);
        var n = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == newer.Id);
        Assert.Equal(600m, o.PaidAmount);
        Assert.Equal(RentInvoiceStatus.PartiallyPaid, o.Status);
        Assert.Equal(400m, o.OutstandingAmount);
        Assert.Equal(0m, n.PaidAmount);
        Assert.Equal(RentInvoiceStatus.Unpaid, n.Status);

        await env.SettleAsync(PaymentPurposeType.Rent, older.Id, 400m, tenant);
        env.Db.ChangeTracker.Clear();
        o = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == older.Id);
        Assert.Equal(RentInvoiceStatus.Paid, o.Status);
        Assert.Equal(0m, o.OutstandingAmount);
        Assert.NotNull(o.PaidAt);
    }

    [Fact]
    public async Task Overdue_invoice_with_late_fee_is_only_paid_when_the_fee_is_paid_too()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, DateTime.UtcNow.Date.AddMonths(-3),
            grace: 3, fixedFee: 100m, percent: 0m);
        var invoice = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(-20));

        Assert.Equal(1, await invoices.ApplyLateFeesAsync(DateTime.UtcNow));
        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 1000m, tenant);
        env.Db.ChangeTracker.Clear();
        var mid = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(RentInvoiceStatus.Overdue, mid.Status);
        Assert.Equal(100m, mid.OutstandingAmount);
        Assert.Null(mid.PaidAt);

        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 100m, tenant);
        env.Db.ChangeTracker.Clear();
        var done = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(RentInvoiceStatus.Paid, done.Status);
        Assert.Equal(0m, done.OutstandingAmount);
    }

    [Fact]
    public async Task Overpayment_closes_the_invoice_and_a_refunded_payment_stops_counting()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var invoice = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(15));

        var payment = await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 1200m, tenant);
        env.Db.ChangeTracker.Clear();
        var paid = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(RentInvoiceStatus.Paid, paid.Status);
        Assert.Equal(0m, paid.OutstandingAmount);

        var row = await env.Db.Payments.SingleAsync(p => p.Id == payment.Id);
        row.Status = PaymentStatus.Refunded;
        await env.Db.SaveChangesAsync();
        await env.NotifyAsync(row, PaymentStatus.Refunded);

        env.Db.ChangeTracker.Clear();
        var reopened = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(0m, reopened.PaidAmount);
        Assert.Equal(RentInvoiceStatus.Unpaid, reopened.Status);
        Assert.Null(reopened.PaidAt);
    }

    [Fact]
    public async Task Pending_or_failed_payments_do_not_change_the_invoice()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var invoice = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(15));

        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 1000m, tenant, PaymentStatus.Failed);
        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 1000m, tenant, PaymentStatus.Pending);
        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 1000m, tenant, PaymentStatus.Review);

        env.Db.ChangeTracker.Clear();
        var stored = await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        Assert.Equal(0m, stored.PaidAmount);
        Assert.Equal(RentInvoiceStatus.Unpaid, stored.Status);
    }

    // ------------------------------------------------------------------ void / end lease

    [Fact]
    public async Task Voided_invoice_cannot_be_paid_and_voiding_is_idempotent()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var tenant = await env.NewUserAsync("tenant");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, tenant, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var invoice = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(15));

        await invoices.VoidAsync(invoice.Id, "admin");
        await invoices.VoidAsync(invoice.Id, "admin");
        await invoices.VoidAsync(int.MaxValue, "admin");   // unknown id is a no-op
        Assert.Equal(RentInvoiceStatus.Void, (await invoices.GetAsync(invoice.Id))!.Status);
        Assert.False((await invoices.PayNowAsync(invoice.Id, tenant)).Success);
    }

    [Fact]
    public async Task Ending_a_lease_voids_future_unpaid_invoices_but_keeps_paid_ones_and_releases_the_property()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var leases = env.Sp.GetRequiredService<ILeaseService>();
        var property = await env.NewPropertyAsync();
        var created = await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, DateTime.UtcNow.Date, null, 1000m, 0m, 5));
        Assert.True((await leases.ActivateAsync(created.Lease!.Id, "admin")).Success);
        Assert.Equal(PropertyStatus.Rented, await env.StatusOfAsync(property.Id));

        var unpaidFuture = await env.NewInvoiceAsync(created.Lease.Id, DateTime.UtcNow.Date.AddDays(45));
        var paidFuture = await env.NewInvoiceAsync(created.Lease.Id, DateTime.UtcNow.Date.AddDays(80));
        paidFuture.PaidAmount = 1000m; paidFuture.Status = RentInvoiceStatus.Paid;
        await env.Db.SaveChangesAsync();

        Assert.True((await leases.EndAsync(created.Lease.Id, "admin", terminated: true)).Success);
        env.Db.ChangeTracker.Clear();
        Assert.Equal(RentInvoiceStatus.Void, (await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == unpaidFuture.Id)).Status);
        Assert.Equal(RentInvoiceStatus.Paid, (await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == paidFuture.Id)).Status);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));

        // generation never bills a terminated lease again
        var generator = env.Sp.GetRequiredService<IRentInvoiceService>();
        Assert.Equal(0, await generator.GenerateDueInvoicesAsync(DateTime.UtcNow.AddMonths(2)));
    }

    [Fact]
    public async Task Lease_input_is_validated_and_only_drafts_can_be_edited_or_activated_once()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var leases = env.Sp.GetRequiredService<ILeaseService>();
        var property = await env.NewPropertyAsync();
        var start = DateTime.UtcNow.Date;

        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 0m, 0m, 5))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, -5m, 0m, 5))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000m, -1m, 5))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000m, 0m, 0))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000m, 0m, 29))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, start.AddDays(-1), 1000m, 0m, 5))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000m, 0m, 5, GraceDaysOverride: 366))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000m, 0m, 5, LateFeePercentOverride: 101m))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(property.Id, "no-such-user", start, null, 1000m, 0m, 5))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(int.MaxValue, tenant, start, null, 1000m, 0m, 5))).Success);
        Assert.Equal(0, await env.Db.Leases.CountAsync());

        var ok = await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, start, null, 1000.456m, 0m, 28));
        Assert.True(ok.Success, ok.Error);
        Assert.Equal(1000.46m, ok.Lease!.MonthlyRent);

        Assert.True((await leases.UpdateAsync(ok.Lease.Id, new CreateLeaseRequest(property.Id, tenant, start, null, 1200m, 0m, 10))).Success);
        Assert.True((await leases.ActivateAsync(ok.Lease.Id, "admin")).Success);
        Assert.False((await leases.ActivateAsync(ok.Lease.Id, "admin")).Success);
        Assert.False((await leases.UpdateAsync(ok.Lease.Id, new CreateLeaseRequest(property.Id, tenant, start, null, 1.00m, 0m, 10))).Success);
        Assert.Equal(1200m, (await leases.GetAsync(ok.Lease.Id))!.MonthlyRent);
    }

    // ------------------------------------------------------------------ IDOR

    [Fact]
    public async Task Tenants_only_see_their_own_leases_and_invoices_and_never_draft_ones()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var leases = env.Sp.GetRequiredService<ILeaseService>();
        var alice = await env.NewUserAsync("alice");
        var bob = await env.NewUserAsync("bob");

        var aliceLease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, alice, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var bobLease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, bob, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var aliceDraft = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, alice, LeaseStatus.Draft, new DateTime(2026, 1, 1));
        var a1 = await env.NewInvoiceAsync(aliceLease.Id, new DateTime(2026, 2, 5));
        var a2 = await env.NewInvoiceAsync(aliceLease.Id, new DateTime(2026, 3, 5));
        var b1 = await env.NewInvoiceAsync(bobLease.Id, new DateTime(2026, 2, 5));
        var draftInvoice = await env.NewInvoiceAsync(aliceDraft.Id, new DateTime(2026, 2, 5));

        var aliceInvoices = await invoices.ListForTenantAsync(alice);
        Assert.Equal(new[] { a1.Id, a2.Id }.OrderBy(x => x), aliceInvoices.Select(i => i.Id).OrderBy(x => x));
        Assert.Equal(new[] { b1.Id }, (await invoices.ListForTenantAsync(bob)).Select(i => i.Id).ToArray());
        Assert.Empty(await invoices.ListForTenantAsync("someone-else"));

        Assert.NotNull(await invoices.GetForTenantAsync(a1.Id, alice));
        Assert.Null(await invoices.GetForTenantAsync(a1.Id, bob));
        Assert.Null(await invoices.GetForTenantAsync(b1.Id, alice));
        Assert.Null(await invoices.GetForTenantAsync(draftInvoice.Id, alice));   // draft lease is invisible even to its tenant

        Assert.Equal(new[] { aliceLease.Id }, (await leases.ListForTenantAsync(alice)).Select(l => l.Id).ToArray());
        Assert.NotNull(await leases.GetForTenantAsync(aliceLease.Id, alice));
        Assert.Null(await leases.GetForTenantAsync(aliceLease.Id, bob));
        Assert.Null(await leases.GetForTenantAsync(aliceDraft.Id, alice));

        // admin views are not user scoped
        Assert.Equal(4, (await invoices.SearchAsync(null, null)).Total);
        Assert.Equal(2, (await invoices.SearchAsync(null, aliceLease.Id)).Total);
    }

    [Fact]
    public async Task Paying_someone_elses_or_a_settled_or_a_draft_invoice_is_refused_before_reaching_the_gateway()
    {
        using var env = await T3Env.CreateAsync();
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();
        var alice = await env.NewUserAsync("alice");
        var bob = await env.NewUserAsync("bob");
        var lease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, alice, LeaseStatus.Active, new DateTime(2026, 1, 1));
        var draftLease = await env.NewLeaseAsync((await env.NewPropertyAsync()).Id, alice, LeaseStatus.Draft, new DateTime(2026, 1, 1));
        var open = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(15));
        var draftInvoice = await env.NewInvoiceAsync(draftLease.Id, DateTime.UtcNow.Date.AddDays(15));
        var settled = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.Date.AddDays(46));
        await env.SettleAsync(PaymentPurposeType.Rent, settled.Id, 1000m, alice);

        Assert.False((await invoices.PayNowAsync(open.Id, bob)).Success);
        Assert.False((await invoices.PayNowAsync(open.Id, "")).Success);
        Assert.False((await invoices.PayNowAsync(draftInvoice.Id, alice)).Success);
        Assert.False((await invoices.PayNowAsync(settled.Id, alice)).Success);
        Assert.False((await invoices.PayNowAsync(int.MaxValue, alice)).Success);

        var asService = new RentInvoiceServiceAccessor(env);
        Assert.False((await asService.PayAsync(open.Id, alice, 0m)).Success);
        Assert.False((await asService.PayAsync(open.Id, alice, -10m)).Success);
        Assert.False((await asService.PayAsync(open.Id, alice, 1000.01m)).Success);

        // nothing was recorded as a payment attempt
        Assert.Equal(1, await env.Db.Payments.CountAsync(p => p.PurposeType == PaymentPurposeType.Rent));
    }

    /// <summary>Thin wrapper over the concrete service for the amount overload (not part of the interface).</summary>
    private sealed class RentInvoiceServiceAccessor
    {
        private readonly T3Env _env;
        public RentInvoiceServiceAccessor(T3Env env) => _env = env;

        public Task<PaymentSessionResult> PayAsync(int invoiceId, string userId, decimal? amount) =>
            _env.Sp.GetRequiredService<BakkahHolding.Infrastructure.Services.Rent.RentInvoiceService>().PayInvoiceAsync(invoiceId, userId, amount);
    }
}
