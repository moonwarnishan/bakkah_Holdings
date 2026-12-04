using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.BookingInstallments;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>M8: deposit / installment maths, booking lifecycle, property status and settlement idempotency.</summary>
public class BookingModuleTests
{
    // ------------------------------------------------------------------ pure maths

    [Theory]
    [InlineData(1000000.00, 100000.00, 3, 0)]
    [InlineData(1000000.01, 100000.00, 7, 0)]
    [InlineData(999999.99, 0.01, 11, 7.5)]
    [InlineData(1234567.89, 234567.89, 12, 12.25)]
    [InlineData(100.00, 1.00, 3, 0)]
    public void Installment_schedule_sums_exactly_and_never_has_a_negative_line(double totalD, double downD, int tenure, double interestD)
    {
        var total = (decimal)totalD;
        var down = (decimal)downD;
        var interest = (decimal)interestD;

        var preview = InstallmentCalculator.Preview(total, down, tenure, interest, new DateTime(2026, 1, 31));

        Assert.Equal(tenure, preview.Lines.Count);
        var expectedInterest = InstallmentCalculator.Round((total - down) * interest / 100m);
        Assert.Equal(expectedInterest, preview.InterestAmount);
        Assert.Equal(total - down + expectedInterest, preview.Lines.Sum(l => l.Amount));
        Assert.All(preview.Lines, l => Assert.True(l.Amount > 0));
        Assert.All(preview.Lines, l => Assert.Equal(l.Amount, decimal.Round(l.Amount, 2)));
        // due dates are monthly, anchored on the first date (no day drift after a short month)
        Assert.Equal(new DateTime(2026, 1, 31), preview.Lines[0].DueDate);
        if (tenure > 1) Assert.Equal(new DateTime(2026, 2, 28), preview.Lines[1].DueDate);
        if (tenure > 2) Assert.Equal(new DateTime(2026, 3, 31), preview.Lines[2].DueDate);
    }

    [Theory]
    [InlineData(0, 0, 3, 0)]
    [InlineData(1000, 1000, 3, 0)]
    [InlineData(1000, -1, 3, 0)]
    [InlineData(1000, 100, 0, 0)]
    [InlineData(1000, 100, 121, 0)]
    [InlineData(1000, 100, 3, -1)]
    [InlineData(1000, 100, 3, 101)]
    public void Installment_preview_rejects_invalid_input(double total, double down, int tenure, double interest)
    {
        Assert.Throws<ArgumentException>(() =>
            InstallmentCalculator.Preview((decimal)total, (decimal)down, tenure, (decimal)interest, DateTime.UtcNow));
    }

    [Fact]
    public void Percent_of_rounds_to_two_decimals_and_clamps()
    {
        Assert.Equal(333.33m, InstallmentCalculator.PercentOf(1000m, 33.333m));
        Assert.Equal(0m, InstallmentCalculator.PercentOf(1000m, -5m));
        Assert.Equal(1000m, InstallmentCalculator.PercentOf(1000m, 250m));
    }

    [Fact]
    public void Bangla_digits_are_normalised()
    {
        Assert.Equal("01712345678", BookingRules.NormalizeDigits("০১৭১২৩৪৫৬৭৮"));
        Assert.True(BookingRules.IsValidPhone(BookingRules.NormalizeDigits("০১৭১২৩৪৫৬৭৮")));
        Assert.False(BookingRules.IsValidPhone("abc"));
    }

    // ------------------------------------------------------------------ lifecycle (real service graph, EF InMemory)

    private sealed record Setup(BakkahWebFactory Factory, IServiceScope Scope, string UserId, int PropertyId);

    private static async Task<Setup> ArrangeAsync(string depositPercent = "0", string tenures = "", string lateFixed = "0", int graceDays = 0, decimal price = 1_000_000m)
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;

        await sp.GetRequiredService<ISiteSettings>().SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.DepositPercent] = depositPercent,
            [SettingKeys.Payment.EmiTenures] = tenures,
            [SettingKeys.Payment.LateFeeFixed] = lateFixed,
            [SettingKeys.Payment.GraceDays] = graceDays.ToString(),
        });

        var userId = await NewUserAsync(sp, "buyer");
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var property = new Property { Title = "Test Villa", Slug = "test-villa-" + Guid.NewGuid().ToString("N")[..6], Price = price, IsActive = true, IsVerified = true, Status = PropertyStatus.Available };
        db.Properties.Add(property);
        await db.SaveChangesAsync();
        return new Setup(factory, scope, userId, property.Id);
    }

    private static async Task<string> NewUserAsync(IServiceProvider sp, string name)
    {
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = name + Guid.NewGuid().ToString("N")[..6], Email = name + "@example.test", FirstName = name, LastName = "Test" };
        var result = await users.CreateAsync(user);
        Assert.True(result.Succeeded);
        return user.Id;
    }

    private static CreateBookingRequest Request(int propertyId, string userId, BookingPaymentMode mode, int? tenure = null, decimal? down = null) =>
        new(propertyId, userId, mode, "Test Buyer", "01712345678", "buyer@example.test", null, tenure, down);

    /// <summary>Records a Paid payment row and runs the matching settlement handler (what M7 does after validation).</summary>
    private static async Task SettleAsync(IServiceProvider sp, PaymentPurposeType purpose, int refId, decimal amount, string userId, bool callTwice = false)
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var payment = new Payment
        {
            TranId = "T" + Guid.NewGuid().ToString("N")[..12], PurposeType = purpose, PurposeRefId = refId, UserId = userId,
            Amount = amount, Currency = "BDT", Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        var settlement = new PaymentSettlement(payment.Id, payment.TranId, purpose, refId, amount, "BDT", userId, PaymentStatus.Paid);
        var handler = sp.GetServices<IPaymentSettlementHandler>().Single(h => h.Purpose == purpose);
        await handler.HandleAsync(settlement);
        if (callTwice) await handler.HandleAsync(settlement);
    }

    private static async Task<Property> PropertyAsync(IServiceProvider sp, int id)
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();
        db.ChangeTracker.Clear();
        return await db.Properties.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    [Fact]
    public async Task Full_payment_reserves_then_sells_and_is_idempotent()
    {
        var s = await ArrangeAsync();
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);
        var booking = created.Booking!;
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Equal(1_000_000m, booking.TotalPrice);
        Assert.Equal(PropertyStatus.Reserved, (await PropertyAsync(sp, s.PropertyId)).Status);

        // second customer cannot book the same property
        var other = await NewUserAsync(sp, "other");
        var second = await bookings.CreateAsync(Request(s.PropertyId, other, BookingPaymentMode.Full));
        Assert.False(second.Success);

        await SettleAsync(sp, PaymentPurposeType.Full, booking.Id, 1_000_000m, s.UserId, callTwice: true);

        var after = await bookings.GetAsync(booking.Id);
        Assert.Equal(BookingStatus.Paid, after!.Status);
        Assert.Equal(1_000_000m, after.PaidAmount);
        Assert.Equal(PropertyStatus.Sold, (await PropertyAsync(sp, s.PropertyId)).Status);

        var done = await bookings.CompleteAsync(booking.Id, "admin");
        Assert.True(done.Success);
        Assert.Equal(BookingStatus.Completed, (await bookings.GetAsync(booking.Id))!.Status);
    }

    [Fact]
    public async Task Deposit_booking_uses_settings_percent_then_balance()
    {
        var s = await ArrangeAsync(depositPercent: "10");
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Deposit));
        Assert.True(created.Success, created.Error);
        var booking = created.Booking!;
        Assert.Equal(100_000m, booking.DepositAmount);
        Assert.Equal(10m, booking.DepositPercent);

        var due = BookingRules.ComputeDue(booking, DateTime.UtcNow);
        Assert.Equal(PaymentPurposeType.Deposit, due!.Purpose);
        Assert.Equal(100_000m, due.Amount);

        await SettleAsync(sp, PaymentPurposeType.Deposit, booking.Id, 100_000m, s.UserId);
        var mid = (await bookings.GetAsync(booking.Id))!;
        Assert.Equal(BookingStatus.DepositPaid, mid.Status);
        Assert.Null(mid.ReservedUntil);
        Assert.Equal(PropertyStatus.Reserved, (await PropertyAsync(sp, s.PropertyId)).Status);

        var balance = BookingRules.ComputeDue(mid, DateTime.UtcNow);
        Assert.Equal(PaymentPurposeType.Full, balance!.Purpose);
        Assert.Equal(900_000m, balance.Amount);

        await SettleAsync(sp, PaymentPurposeType.Full, booking.Id, 900_000m, s.UserId);
        Assert.Equal(BookingStatus.Paid, (await bookings.GetAsync(booking.Id))!.Status);
        Assert.Equal(PropertyStatus.Sold, (await PropertyAsync(sp, s.PropertyId)).Status);
    }

    [Fact]
    public async Task Deposit_option_is_refused_when_the_percent_is_zero()
    {
        var s = await ArrangeAsync(depositPercent: "0");
        using var _f = s.Factory; using var _s = s.Scope;
        var result = await s.Scope.ServiceProvider.GetRequiredService<IBookingService>()
            .CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Deposit));
        Assert.False(result.Success);
        Assert.Equal(PropertyStatus.Available, (await PropertyAsync(s.Scope.ServiceProvider, s.PropertyId)).Status);
    }

    [Fact]
    public async Task Installment_plan_is_generated_paid_in_order_and_completes_the_booking()
    {
        var s = await ArrangeAsync(depositPercent: "10", tenures: "3,6");
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();
        var installments = sp.GetRequiredService<IInstallmentService>();

        // down payment below the configured minimum, or a tenure that is not enabled, is refused
        Assert.False((await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Installment, 3, 50_000m))).Success);
        Assert.False((await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Installment, 5, 100_000m))).Success);

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Installment, 3, 100_000m));
        Assert.True(created.Success, created.Error);
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        var lines = plan.Installments.OrderBy(i => i.Number).ToList();
        Assert.Equal(new[] { 0, 1, 2, 3 }, lines.Select(i => i.Number).ToArray());
        Assert.Equal(100_000m, lines[0].Amount);
        Assert.Equal(900_000m, lines.Skip(1).Sum(i => i.Amount));
        Assert.Equal(1_000_000m, lines.Sum(i => i.Amount));

        // the down payment must be paid first
        var early = await installments.PayInstallmentAsync(lines[1].Id, s.UserId);
        Assert.False(early.Success);

        // another customer cannot touch this plan or its installments
        var stranger = await NewUserAsync(sp, "stranger");
        Assert.Null(await installments.GetPlanForUserAsync(plan.Id, stranger));
        Assert.Null(await installments.GetInstallmentForUserAsync(lines[0].Id, stranger));
        Assert.Null(await bookings.GetForUserAsync(created.Booking.Id, stranger));
        Assert.False((await installments.PayInstallmentAsync(lines[0].Id, stranger)).Success);

        await SettleAsync(sp, PaymentPurposeType.Installment, lines[0].Id, 100_000m, s.UserId, callTwice: true);
        var afterDown = (await bookings.GetAsync(created.Booking.Id))!;
        Assert.Equal(BookingStatus.DepositPaid, afterDown.Status);
        Assert.Equal(100_000m, afterDown.PaidAmount);

        await SettleAsync(sp, PaymentPurposeType.Installment, lines[1].Id, lines[1].Amount, s.UserId);
        Assert.Equal(BookingStatus.PartiallyPaid, (await bookings.GetAsync(created.Booking.Id))!.Status);
        Assert.Equal(PropertyStatus.Reserved, (await PropertyAsync(sp, s.PropertyId)).Status);

        await SettleAsync(sp, PaymentPurposeType.Installment, lines[2].Id, lines[2].Amount, s.UserId);
        await SettleAsync(sp, PaymentPurposeType.Installment, lines[3].Id, lines[3].Amount, s.UserId);

        var done = (await bookings.GetAsync(created.Booking.Id))!;
        Assert.Equal(BookingStatus.Paid, done.Status);
        Assert.Equal(1_000_000m, done.PaidAmount);
        Assert.Equal(InstallmentPlanStatus.Completed, done.InstallmentPlan!.Status);
        Assert.Equal(PropertyStatus.Sold, (await PropertyAsync(sp, s.PropertyId)).Status);
    }

    [Fact]
    public async Task Cancelling_releases_the_property_and_customers_cannot_cancel_paid_bookings()
    {
        var s = await ArrangeAsync(depositPercent: "10");
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Deposit));
        var id = created.Booking!.Id;

        // someone else cannot cancel it
        var stranger = await NewUserAsync(sp, "stranger");
        Assert.False((await bookings.CancelAsync(id, stranger, isAdmin: false, null)).Success);

        // the owner can while nothing is paid
        Assert.True((await bookings.CancelAsync(id, s.UserId, isAdmin: false, "changed my mind")).Success);
        Assert.Equal(PropertyStatus.Available, (await PropertyAsync(sp, s.PropertyId)).Status);

        // book again, pay the deposit: now only an admin can cancel
        var again = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Deposit));
        Assert.True(again.Success, again.Error);
        await SettleAsync(sp, PaymentPurposeType.Deposit, again.Booking!.Id, 100_000m, s.UserId);
        Assert.False((await bookings.CancelAsync(again.Booking.Id, s.UserId, isAdmin: false, null)).Success);
        Assert.True((await bookings.CancelAsync(again.Booking.Id, "admin", isAdmin: true, "policy")).Success);
        Assert.Equal(PropertyStatus.Available, (await PropertyAsync(sp, s.PropertyId)).Status);
    }

    [Fact]
    public async Task Unpaid_bookings_expire_and_release_the_property()
    {
        var s = await ArrangeAsync();
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();
        var db = sp.GetRequiredService<ApplicationDbContext>();

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Full));
        var booking = await db.Bookings.SingleAsync(b => b.Id == created.Booking!.Id);
        booking.ReservedUntil = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        Assert.Equal(1, await bookings.ExpireStaleAsync());
        Assert.Equal(BookingStatus.Expired, (await bookings.GetAsync(booking.Id))!.Status);
        Assert.Equal(PropertyStatus.Available, (await PropertyAsync(sp, s.PropertyId)).Status);

        // a payment that arrives after expiry revives the booking while the property is still free
        await SettleAsync(sp, PaymentPurposeType.Full, booking.Id, 1_000_000m, s.UserId);
        Assert.Equal(BookingStatus.Paid, (await bookings.GetAsync(booking.Id))!.Status);
        Assert.Equal(PropertyStatus.Sold, (await PropertyAsync(sp, s.PropertyId)).Status);
    }

    [Fact]
    public async Task Overdue_installments_get_the_configured_late_fee_once()
    {
        var s = await ArrangeAsync(depositPercent: "10", tenures: "3", lateFixed: "50", graceDays: 2);
        using var _f = s.Factory; using var _s = s.Scope;
        var sp = s.Scope.ServiceProvider;
        var bookings = sp.GetRequiredService<IBookingService>();
        var installments = sp.GetRequiredService<IInstallmentService>();
        var db = sp.GetRequiredService<ApplicationDbContext>();

        var created = await bookings.CreateAsync(Request(s.PropertyId, s.UserId, BookingPaymentMode.Installment, 3, 100_000m));
        Assert.True(created.Success, created.Error);
        var plan = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!;
        var first = await db.Installments.SingleAsync(i => i.InstallmentPlanId == plan.Id && i.Number == 1);

        // inside the grace period: not overdue yet
        first.DueDate = DateTime.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        Assert.Equal(0, await installments.MarkOverdueAsync(DateTime.UtcNow));

        first.DueDate = DateTime.UtcNow.AddDays(-5);
        await db.SaveChangesAsync();
        Assert.Equal(1, await installments.MarkOverdueAsync(DateTime.UtcNow));
        Assert.Equal(0, await installments.MarkOverdueAsync(DateTime.UtcNow));

        db.ChangeTracker.Clear();
        var overdue = await db.Installments.AsNoTracking().SingleAsync(i => i.Id == first.Id);
        Assert.Equal(InstallmentStatus.Overdue, overdue.Status);
        Assert.Equal(50m, overdue.LateFee);
        Assert.Equal(overdue.Amount + 50m, overdue.OutstandingAmount);
    }
}
