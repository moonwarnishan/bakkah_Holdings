using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.BookingInstallments;

namespace BakkahHolding.Tests;

/// <summary>T3: booking, installment plan, property status transitions and customer isolation (real services, EF InMemory).</summary>
public class T3BookingFlowTests
{
    // ------------------------------------------------------------------ installment plan persistence

    [Fact]
    public async Task Plan_for_odd_price_sums_to_the_booking_total_with_zero_interest_and_monthly_due_dates()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "7");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync(999_999.99m);
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 7, 100_000m));
        Assert.True(created.Success, created.Error);
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;

        Assert.Equal(0m, plan.InterestPercent);
        Assert.Equal(7, plan.TenureMonths);
        var lines = plan.Installments.OrderBy(i => i.Number).ToList();
        Assert.Equal(0, lines[0].Number);
        Assert.Equal(100_000m, lines[0].Amount);
        Assert.Equal(999_999.99m, lines.Sum(l => l.Amount));
        Assert.Equal(999_999.99m, (await bookings.GetAsync(created.Booking.Id))!.TotalPrice);
        Assert.All(lines, l => Assert.Equal(InstallmentStatus.Pending, l.Status));

        var scheduled = lines.Where(l => l.Number > 0).ToList();
        for (var i = 1; i < scheduled.Count; i++)
            Assert.Equal(scheduled[0].DueDate.Date.AddMonths(i), scheduled[i].DueDate.Date);
        Assert.True(scheduled[0].DueDate > DateTime.UtcNow);
    }

    [Fact]
    public async Task Only_one_active_plan_per_booking_and_a_closed_booking_cannot_get_one()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        Assert.True(created.Success, created.Error);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            installments.CreatePlanAsync(new CreateInstallmentPlanRequest(created.Booking!.Id, 3, 100_000m, 0m, null)));

        Assert.True((await bookings.CancelAsync(created.Booking.Id, buyer, false, null)).Success);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            installments.CreatePlanAsync(new CreateInstallmentPlanRequest(created.Booking.Id, 3, 100_000m, 0m, null)));
    }

    // ------------------------------------------------------------------ partial payments and ordering

    [Fact]
    public async Task Next_due_is_always_the_oldest_unpaid_line_and_partial_payments_leave_the_remainder_on_that_line()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var bookingId = created.Booking!.Id;
        var lines = (await installments.GetPlanForBookingAsync(bookingId))!.Installments.OrderBy(i => i.Number).ToList();

        // 1. nothing paid: the down payment is due
        var due = BookingRules.ComputeDue((await bookings.GetAsync(bookingId))!, DateTime.UtcNow)!;
        Assert.Equal(lines[0].Id, due.RefId);
        Assert.Equal(100_000m, due.Amount);

        // 2. a partial payment of the down payment leaves the same line due for the remainder
        await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, 40_000m, buyer);
        due = BookingRules.ComputeDue((await bookings.GetAsync(bookingId))!, DateTime.UtcNow)!;
        Assert.Equal(lines[0].Id, due.RefId);
        Assert.Equal(60_000m, due.Amount);
        env.Db.ChangeTracker.Clear();
        var down = await env.Db.Installments.AsNoTracking().SingleAsync(i => i.Id == lines[0].Id);
        Assert.Equal(InstallmentStatus.PartiallyPaid, down.Status);
        Assert.Equal(40_000m, down.PaidAmount);
        Assert.Null(down.PaidAt);
        Assert.Equal(BookingStatus.PartiallyPaid, (await bookings.GetAsync(bookingId))!.Status);

        // later lines stay locked while the down payment is open
        Assert.False((await installments.PayInstallmentAsync(lines[1].Id, buyer)).Success);

        // 3. the rest of the down payment confirms it, then line 1 is due
        await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, 60_000m, buyer);
        due = BookingRules.ComputeDue((await bookings.GetAsync(bookingId))!, DateTime.UtcNow)!;
        Assert.Equal(lines[1].Id, due.RefId);
        Assert.Equal(lines[1].Amount, due.Amount);
        Assert.Equal(BookingStatus.DepositPaid, (await bookings.GetAsync(bookingId))!.Status);

        // 4. partial payment on line 1 keeps line 1 as the next due, with the remaining balance
        var half = Math.Round(lines[1].Amount / 2m, 2);
        await env.SettleAsync(PaymentPurposeType.Installment, lines[1].Id, half, buyer);
        due = BookingRules.ComputeDue((await bookings.GetAsync(bookingId))!, DateTime.UtcNow)!;
        Assert.Equal(lines[1].Id, due.RefId);
        Assert.Equal(lines[1].Amount - half, due.Amount);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Settling_the_same_payment_repeatedly_never_double_counts()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var lines = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!.Installments.OrderBy(i => i.Number).ToList();

        var payment = await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, 100_000m, buyer);
        await env.NotifyAsync(payment, PaymentStatus.Paid);
        await env.NotifyAsync(payment, PaymentStatus.Paid);
        await installments.ApplyPaymentAsync(lines[0].Id, 100_000m, DateTime.UtcNow);

        var booking = (await bookings.GetAsync(created.Booking.Id))!;
        Assert.Equal(100_000m, booking.PaidAmount);
        Assert.Equal(BookingStatus.DepositPaid, booking.Status);
    }

    // ------------------------------------------------------------------ overdue

    [Fact]
    public async Task Overdue_marks_only_unpaid_scheduled_lines_and_default_late_fee_is_zero()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        var lines = await env.Db.Installments.Where(i => i.InstallmentPlanId == plan.Id).OrderBy(i => i.Number).ToListAsync();

        // pay line 1 fully, leave the down payment and lines 2-3 open, make everything long overdue
        await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, lines[0].Amount, buyer);
        await env.SettleAsync(PaymentPurposeType.Installment, lines[1].Id, lines[1].Amount, buyer);
        env.Db.ChangeTracker.Clear();
        foreach (var l in await env.Db.Installments.Where(i => i.InstallmentPlanId == plan.Id).ToListAsync())
            l.DueDate = DateTime.UtcNow.AddDays(-60);
        await env.Db.SaveChangesAsync();

        Assert.Equal(2, await installments.MarkOverdueAsync(DateTime.UtcNow));

        env.Db.ChangeTracker.Clear();
        var after = await env.Db.Installments.AsNoTracking().Where(i => i.InstallmentPlanId == plan.Id).OrderBy(i => i.Number).ToListAsync();
        Assert.Equal(InstallmentStatus.Paid, after[0].Status);     // down payment: paid, never overdue
        Assert.Equal(InstallmentStatus.Paid, after[1].Status);
        Assert.Equal(InstallmentStatus.Overdue, after[2].Status);
        Assert.Equal(InstallmentStatus.Overdue, after[3].Status);
        Assert.All(after, l => Assert.Equal(0m, l.LateFee));
        Assert.Equal(0, await installments.MarkOverdueAsync(DateTime.UtcNow)); // idempotent
    }

    [Fact]
    public async Task Down_payment_line_is_never_marked_overdue()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3", lateFixed: "25");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        foreach (var l in await env.Db.Installments.Where(i => i.InstallmentPlanId == plan.Id && i.Number == 0).ToListAsync())
            l.DueDate = DateTime.UtcNow.AddDays(-90);
        await env.Db.SaveChangesAsync();

        Assert.Equal(0, await installments.MarkOverdueAsync(DateTime.UtcNow));
        env.Db.ChangeTracker.Clear();
        var down = await env.Db.Installments.AsNoTracking().SingleAsync(i => i.InstallmentPlanId == plan.Id && i.Number == 0);
        Assert.Equal(InstallmentStatus.Pending, down.Status);
        Assert.Equal(0m, down.LateFee);
    }

    [Fact]
    public async Task Overdue_line_with_late_fee_needs_amount_plus_fee_to_be_paid_and_percent_rule_is_used()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3", lateFixed: "10", latePercent: "1", graceDays: 0);
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        var lines = await env.Db.Installments.Where(i => i.InstallmentPlanId == plan.Id).OrderBy(i => i.Number).ToListAsync();
        await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, lines[0].Amount, buyer);

        var first = await env.Db.Installments.SingleAsync(i => i.Id == lines[1].Id);
        first.DueDate = DateTime.UtcNow.AddDays(-3);
        await env.Db.SaveChangesAsync();
        Assert.Equal(1, await installments.MarkOverdueAsync(DateTime.UtcNow));

        env.Db.ChangeTracker.Clear();
        var overdue = await env.Db.Installments.AsNoTracking().SingleAsync(i => i.Id == lines[1].Id);
        var expectedFee = Math.Round(10m + overdue.Amount * 1m / 100m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(expectedFee, overdue.LateFee);

        // paying only the base amount does not close an overdue line with a fee
        await env.SettleAsync(PaymentPurposeType.Installment, overdue.Id, overdue.Amount, buyer);
        env.Db.ChangeTracker.Clear();
        var still = await env.Db.Installments.AsNoTracking().SingleAsync(i => i.Id == overdue.Id);
        Assert.NotEqual(InstallmentStatus.Paid, still.Status);
        Assert.Equal(expectedFee, still.OutstandingAmount);

        await env.SettleAsync(PaymentPurposeType.Installment, overdue.Id, expectedFee, buyer);
        env.Db.ChangeTracker.Clear();
        var closed = await env.Db.Installments.AsNoTracking().SingleAsync(i => i.Id == overdue.Id);
        Assert.Equal(InstallmentStatus.Paid, closed.Status);
        Assert.Equal(0m, closed.OutstandingAmount);
        Assert.NotNull(closed.PaidAt);
    }

    [Fact]
    public async Task Cancelled_plans_are_not_marked_overdue()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        foreach (var l in await env.Db.Installments.Where(i => i.InstallmentPlanId == plan.Id).ToListAsync())
            l.DueDate = DateTime.UtcNow.AddDays(-60);
        await env.Db.SaveChangesAsync();

        await installments.CancelPlanAsync(plan.Id, "admin");
        Assert.Equal(0, await installments.MarkOverdueAsync(DateTime.UtcNow));

        env.Db.ChangeTracker.Clear();
        var after = await env.Db.Installments.AsNoTracking().Where(i => i.InstallmentPlanId == plan.Id).ToListAsync();
        Assert.All(after, l => Assert.Equal(InstallmentStatus.Cancelled, l.Status));
    }

    // ------------------------------------------------------------------ property status transitions

    [Fact]
    public async Task Property_goes_Available_to_Reserved_to_Sold_and_back_to_Available_when_cancelled_by_admin()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));
        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));

        await env.SettleAsync(PaymentPurposeType.Full, created.Booking!.Id, 1_000_000m, buyer);
        Assert.Equal(PropertyStatus.Sold, await env.StatusOfAsync(property.Id));

        Assert.True((await bookings.CancelAsync(created.Booking.Id, "admin", true, "test")).Success);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Reserved_property_can_be_booked_again_after_the_hold_expires_and_sold_property_never()
    {
        using var env = await T3Env.CreateAsync();
        var first = await env.NewUserAsync("first");
        var second = await env.NewUserAsync("second");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        var one = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, first, BookingPaymentMode.Full));
        Assert.True(one.Success);
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(property.Id, second, BookingPaymentMode.Full))).Success);

        var entity = await env.Db.Bookings.SingleAsync(b => b.Id == one.Booking!.Id);
        entity.ReservedUntil = DateTime.UtcNow.AddMinutes(-5);
        await env.Db.SaveChangesAsync();
        Assert.Equal(1, await bookings.ExpireStaleAsync());
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));

        var two = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, second, BookingPaymentMode.Full));
        Assert.True(two.Success, two.Error);
        await env.SettleAsync(PaymentPurposeType.Full, two.Booking!.Id, 1_000_000m, second);
        Assert.Equal(PropertyStatus.Sold, await env.StatusOfAsync(property.Id));
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(property.Id, first, BookingPaymentMode.Full))).Success);
    }

    [Fact]
    public async Task Hold_that_has_not_expired_is_not_touched_by_the_expiry_job()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success);
        Assert.Equal(0, await bookings.ExpireStaleAsync());
        Assert.Equal(BookingStatus.Pending, (await bookings.GetAsync(created.Booking!.Id))!.Status);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Expiry_is_skipped_while_a_recent_gateway_payment_is_in_flight()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        var entity = await env.Db.Bookings.SingleAsync(b => b.Id == created.Booking!.Id);
        entity.ReservedUntil = DateTime.UtcNow.AddMinutes(-1);
        env.Db.Payments.Add(new Payment
        {
            TranId = "T3-INFLIGHT-" + Guid.NewGuid().ToString("N")[..8], PurposeType = PaymentPurposeType.Full, PurposeRefId = entity.Id,
            UserId = buyer, Amount = 1_000_000m, Currency = "BDT", Status = PaymentStatus.Pending
        });
        await env.Db.SaveChangesAsync();

        Assert.Equal(0, await bookings.ExpireStaleAsync());
        Assert.Equal(BookingStatus.Pending, (await bookings.GetAsync(entity.Id))!.Status);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Cancelling_an_installment_booking_cancels_the_plan_and_releases_the_property()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        Assert.True(created.Success, created.Error);
        Assert.True((await bookings.CancelAsync(created.Booking!.Id, buyer, false, "no longer needed")).Success);

        var plan = (await installments.GetPlanForBookingAsync(created.Booking.Id))!;
        Assert.Equal(InstallmentPlanStatus.Cancelled, plan.Status);
        Assert.All(plan.Installments, l => Assert.Equal(InstallmentStatus.Cancelled, l.Status));
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));
        Assert.Null(BookingRules.ComputeDue((await bookings.GetAsync(created.Booking.Id))!, DateTime.UtcNow));
    }

    [Fact]
    public async Task Completing_requires_full_payment_and_keeps_the_property_Sold()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Deposit));
        Assert.False((await bookings.CompleteAsync(created.Booking!.Id, "admin")).Success);

        await env.SettleAsync(PaymentPurposeType.Deposit, created.Booking.Id, 100_000m, buyer);
        Assert.False((await bookings.CompleteAsync(created.Booking.Id, "admin")).Success);
        await env.SettleAsync(PaymentPurposeType.Full, created.Booking.Id, 900_000m, buyer);

        Assert.True((await bookings.CompleteAsync(created.Booking.Id, "admin")).Success);
        Assert.True((await bookings.CompleteAsync(created.Booking.Id, "admin")).Success); // idempotent
        Assert.Equal(PropertyStatus.Sold, await env.StatusOfAsync(property.Id));
        Assert.False((await bookings.CancelAsync(created.Booking.Id, "admin", true, null)).Success);
    }

    [Fact]
    public async Task Property_goes_Available_to_Rented_to_Available_through_a_lease()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var property = await env.NewPropertyAsync();
        var leases = env.Sp.GetRequiredService<ILeaseService>();

        var draft = await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, DateTime.UtcNow.Date, null, 1500m, 3000m, 5));
        Assert.True(draft.Success, draft.Error);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id)); // a draft changes nothing

        Assert.True((await leases.ActivateAsync(draft.Lease!.Id, "admin")).Success);
        Assert.Equal(PropertyStatus.Rented, await env.StatusOfAsync(property.Id));

        Assert.True((await leases.EndAsync(draft.Lease.Id, "admin", terminated: false)).Success);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));

        // and it can be leased again afterwards
        var again = await leases.CreateAsync(new CreateLeaseRequest(property.Id, tenant, DateTime.UtcNow.Date, null, 1500m, 0m, 5));
        Assert.True(again.Success, again.Error);
        Assert.True((await leases.ActivateAsync(again.Lease!.Id, "admin")).Success);
        Assert.Equal(PropertyStatus.Rented, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Rented_property_cannot_be_booked_and_reserved_or_sold_property_cannot_be_leased()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10");
        var user = await env.NewUserAsync("user");
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var leases = env.Sp.GetRequiredService<ILeaseService>();

        var rented = await env.NewPropertyAsync();
        var lease = await leases.CreateAsync(new CreateLeaseRequest(rented.Id, user, DateTime.UtcNow.Date, null, 1000m, 0m, 1));
        Assert.True((await leases.ActivateAsync(lease.Lease!.Id, "admin")).Success);
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(rented.Id, user, BookingPaymentMode.Full))).Success);
        Assert.Equal(PropertyStatus.Rented, await env.StatusOfAsync(rented.Id));

        var reserved = await env.NewPropertyAsync();
        Assert.True((await bookings.CreateAsync(T3Env.BookingRequest(reserved.Id, user, BookingPaymentMode.Full))).Success);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(reserved.Id, user, DateTime.UtcNow.Date, null, 1000m, 0m, 1))).Success);

        var sold = await env.NewPropertyAsync(status: PropertyStatus.Sold);
        Assert.False((await leases.CreateAsync(new CreateLeaseRequest(sold.Id, user, DateTime.UtcNow.Date, null, 1000m, 0m, 1))).Success);
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(sold.Id, user, BookingPaymentMode.Full))).Success);
    }

    [Fact]
    public async Task Recompute_is_the_single_source_of_truth_and_is_stable()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        // a stale Reserved flag with no booking behind it is released
        var entity = await env.Db.Properties.SingleAsync(p => p.Id == property.Id);
        entity.Status = PropertyStatus.Reserved;
        await env.Db.SaveChangesAsync();
        await bookings.RecomputePropertyStatusAsync(property.Id);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success);
        await bookings.RecomputePropertyStatusAsync(property.Id);
        await bookings.RecomputePropertyStatusAsync(property.Id);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));

        // an unknown property id is ignored
        await bookings.RecomputePropertyStatusAsync(int.MaxValue);
    }

    // ------------------------------------------------------------------ validation

    [Fact]
    public async Task Booking_input_is_validated_server_side_and_unavailable_properties_are_refused()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(property.Id, buyer, BookingPaymentMode.Full, "", "01712345678", null, null))).Success);
        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(property.Id, buyer, BookingPaymentMode.Full, "A", "abc", null, null))).Success);
        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(property.Id, buyer, BookingPaymentMode.Full, "A", "01712345678", "not-an-email", null))).Success);
        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(property.Id, "missing-user", BookingPaymentMode.Full, "A", "01712345678", null, null))).Success);
        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(property.Id, buyer, (BookingPaymentMode)99, "A", "01712345678", null, null))).Success);
        Assert.False((await bookings.CreateAsync(new CreateBookingRequest(int.MaxValue, buyer, BookingPaymentMode.Full, "A", "01712345678", null, null))).Success);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));

        var inactive = await env.NewPropertyAsync();
        (await env.Db.Properties.SingleAsync(p => p.Id == inactive.Id)).IsActive = false;
        var unverified = await env.NewPropertyAsync();
        (await env.Db.Properties.SingleAsync(p => p.Id == unverified.Id)).IsVerified = false;
        var free = await env.NewPropertyAsync(price: 0m);
        await env.Db.SaveChangesAsync();
        foreach (var p in new[] { inactive, unverified, free })
            Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(p.Id, buyer, BookingPaymentMode.Full))).Success);

        // Bangla digits in the phone number are accepted
        var bangla = await bookings.CreateAsync(new CreateBookingRequest(property.Id, buyer, BookingPaymentMode.Full, "Buyer", "০১৭১২৩৪৫৬৭৮", null, null));
        Assert.True(bangla.Success, bangla.Error);
        Assert.Equal("01712345678", bangla.Booking!.ContactPhone);
    }

    [Fact]
    public async Task A_customer_cannot_hold_more_than_the_allowed_number_of_unpaid_reservations()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        for (var i = 0; i < BookingRules.MaxOpenPendingPerUser; i++)
        {
            var p = await env.NewPropertyAsync();
            Assert.True((await bookings.CreateAsync(T3Env.BookingRequest(p.Id, buyer, BookingPaymentMode.Full))).Success);
        }
        var extra = await env.NewPropertyAsync();
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(extra.Id, buyer, BookingPaymentMode.Full))).Success);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(extra.Id));
    }

    // ------------------------------------------------------------------ IDOR

    [Fact]
    public async Task Customers_only_see_and_pay_their_own_bookings_plans_and_installments()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var alice = await env.NewUserAsync("alice");
        var bob = await env.NewUserAsync("bob");
        var propA = await env.NewPropertyAsync();
        var propB = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var a = await bookings.CreateAsync(T3Env.BookingRequest(propA.Id, alice, BookingPaymentMode.Installment, 3, 100_000m));
        var b = await bookings.CreateAsync(T3Env.BookingRequest(propB.Id, bob, BookingPaymentMode.Full));
        Assert.True(a.Success, a.Error);
        Assert.True(b.Success, b.Error);

        var aliceList = await bookings.ListForUserAsync(alice);
        Assert.Equal(new[] { a.Booking!.Id }, aliceList.Select(x => x.Id).ToArray());
        var bobList = await bookings.ListForUserAsync(bob);
        Assert.Equal(new[] { b.Booking!.Id }, bobList.Select(x => x.Id).ToArray());
        Assert.Empty(await bookings.ListForUserAsync("someone-else"));

        Assert.NotNull(await bookings.GetForUserAsync(a.Booking.Id, alice));
        Assert.Null(await bookings.GetForUserAsync(a.Booking.Id, bob));
        Assert.Null(await bookings.GetForUserAsync(b.Booking.Id, alice));

        // payments: the foreign booking never reaches the gateway
        Assert.False((await bookings.StartPaymentAsync(a.Booking.Id, bob)).Success);
        Assert.False((await bookings.StartPaymentAsync(b.Booking.Id, alice)).Success);

        // cancelling someone else's booking is refused and changes nothing
        Assert.False((await bookings.CancelAsync(a.Booking.Id, bob, false, null)).Success);
        Assert.Equal(BookingStatus.Pending, (await bookings.GetAsync(a.Booking.Id))!.Status);

        var plan = (await installments.GetPlanForBookingAsync(a.Booking.Id))!;
        var line = plan.Installments.First();
        Assert.NotNull(await installments.GetPlanForUserAsync(plan.Id, alice));
        Assert.Null(await installments.GetPlanForUserAsync(plan.Id, bob));
        Assert.NotNull(await installments.GetInstallmentForUserAsync(line.Id, alice));
        Assert.Null(await installments.GetInstallmentForUserAsync(line.Id, bob));
        Assert.Single(await installments.ListPlansForUserAsync(alice));
        Assert.Empty(await installments.ListPlansForUserAsync(bob));
        Assert.False((await installments.PayInstallmentAsync(line.Id, bob)).Success);
    }

    [Fact]
    public async Task Admin_search_can_filter_by_user_status_and_text_and_pages_safely()
    {
        using var env = await T3Env.CreateAsync();
        var alice = await env.NewUserAsync("alice");
        var bob = await env.NewUserAsync("bob");
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var pa = await env.NewPropertyAsync();
        var pb = await env.NewPropertyAsync();
        await bookings.CreateAsync(T3Env.BookingRequest(pa.Id, alice, BookingPaymentMode.Full));
        await bookings.CreateAsync(T3Env.BookingRequest(pb.Id, bob, BookingPaymentMode.Full));

        Assert.Equal(2, (await bookings.SearchAsync(new BookingSearch())).Total);
        Assert.Equal(1, (await bookings.SearchAsync(new BookingSearch(UserId: alice))).Total);
        Assert.Equal(1, (await bookings.SearchAsync(new BookingSearch(PropertyId: pb.Id))).Total);
        Assert.Equal(0, (await bookings.SearchAsync(new BookingSearch(Status: BookingStatus.Paid))).Total);
        var weird = await bookings.SearchAsync(new BookingSearch(Page: -5, PageSize: 100000));
        Assert.Equal(1, weird.Page);
        Assert.InRange(weird.PageSize, 1, 100);
    }
}
