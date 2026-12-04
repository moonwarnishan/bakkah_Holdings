using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Tests.Sql;

/// <summary>Thread-safe settlement handler that records how many times each payment was settled.</summary>
public sealed class SqlCountingSettlementHandler : IPaymentSettlementHandler
{
    public ConcurrentDictionary<int, int> Calls { get; } = new();
    public PaymentPurposeType Purpose => PaymentPurposeType.Service;

    public Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        Calls.AddOrUpdate(settlement.PaymentId, 1, (_, n) => n + 1);
        return Task.CompletedTask;
    }
}

/// <summary>Payment confirmation races and property status recompute on a real SQL Server database.</summary>
public class SqlPaymentRaceAndStatusTests : IClassFixture<SqlAppFixture>
{
    private readonly SqlAppFixture _fx;

    public SqlPaymentRaceAndStatusTests(SqlAppFixture fx) => _fx = fx;

    private static GatewayCallback Callback(string source, string tranId, string valId) =>
        new(source, tranId, valId, "VALID", null, null, null, "{\"sql\":true}");

    // ---- Double ConfirmPayment race ------------------------------------------------------------

    [SqlFact]
    public async Task Concurrent_ConfirmPayment_from_two_contexts_settles_exactly_once()
    {
        var handler = new SqlCountingSettlementHandler();
        var gateway = new T2Gateway();
        using var factory = _fx.Factory!.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<ISslCommerzGateway>();
            s.AddSingleton<ISslCommerzGateway>(gateway);
            s.RemoveAll<IPaymentSettlementHandler>();
            s.AddSingleton<IPaymentSettlementHandler>(handler);
        }));

        const int rounds = 5;
        for (var round = 0; round < rounds; round++)
        {
            var tran = "RACE-" + Guid.NewGuid().ToString("N");
            var val = "VAL-" + Guid.NewGuid().ToString("N");
            int paymentId;
            await using (var seed = _fx.NewContext())
            {
                var p = SqlData.NewPayment(tran, 2500m);
                p.ExpiresAt = DateTime.UtcNow.AddMinutes(30);
                p.GatewayPageUrl = "https://sandbox.sslcommerz.com/EasyCheckOut/" + tran;
                seed.Payments.Add(p);
                await seed.SaveChangesAsync();
                paymentId = p.Id;
            }
            gateway.Validations[val] = T2Gateway.Valid(tran, val, 2500m, bankTran: "BANK-" + Guid.NewGuid().ToString("N"));

            // IPN and the browser success redirect arrive at the same moment, each with its own scope and DbContext.
            async Task<ConfirmPaymentResult> Confirm(string source)
            {
                using var scope = factory.Services.CreateScope();
                var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
                await Task.Yield();
                return await payments.ConfirmPaymentAsync(tran, Callback(source, tran, val));
            }

            var results = await Task.WhenAll(Task.Run(() => Confirm("ipn")), Task.Run(() => Confirm("success")));

            // Never more than one settlement and never more than one Paid ledger credit, whatever the interleaving.
            Assert.True(handler.Calls.GetValueOrDefault(paymentId) <= 1, "The payment was settled more than once.");
            Assert.True(results.Count(r => r.Success && !r.AlreadyProcessed) <= 1);

            await using (var mid = _fx.NewContext())
            {
                Assert.True(await mid.PaymentLedgerEntries.CountAsync(e => e.PaymentId == paymentId && e.EntryType == LedgerEntryType.Paid) <= 1);
            }

            // A later retry (the next IPN or the reconciliation job) converges on exactly one settlement.
            using (var retryScope = factory.Services.CreateScope())
            {
                var payments = retryScope.ServiceProvider.GetRequiredService<IPaymentService>();
                var retry = await payments.ConfirmPaymentAsync(tran, Callback("ipn", tran, val));
                Assert.True(retry.Success);
                Assert.Equal(PaymentStatus.Paid, retry.Status);
            }

            await using var check = _fx.NewContext();
            var stored = await check.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId);
            Assert.Equal(PaymentStatus.Paid, stored.Status);
            Assert.NotNull(stored.PaidAt);
            Assert.Equal(1, handler.Calls.GetValueOrDefault(paymentId));

            var paidEntries = await check.PaymentLedgerEntries.AsNoTracking()
                .Where(e => e.PaymentId == paymentId && e.EntryType == LedgerEntryType.Paid).ToListAsync();
            var entry = Assert.Single(paidEntries);
            Assert.Equal(2500m, entry.Amount);
            Assert.Equal(LedgerDirection.Credit, entry.Direction);
        }
    }

    [SqlFact]
    public async Task Confirming_a_paid_payment_again_is_a_no_op()
    {
        var handler = new SqlCountingSettlementHandler();
        var gateway = new T2Gateway();
        using var factory = _fx.Factory!.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<ISslCommerzGateway>();
            s.AddSingleton<ISslCommerzGateway>(gateway);
            s.RemoveAll<IPaymentSettlementHandler>();
            s.AddSingleton<IPaymentSettlementHandler>(handler);
        }));

        var tran = "ONCE-" + Guid.NewGuid().ToString("N");
        var val = "VAL-" + Guid.NewGuid().ToString("N");
        int paymentId;
        await using (var seed = _fx.NewContext())
        {
            var p = SqlData.NewPayment(tran, 99.99m);
            seed.Payments.Add(p);
            await seed.SaveChangesAsync();
            paymentId = p.Id;
        }
        gateway.Validations[val] = T2Gateway.Valid(tran, val, 99.99m, bankTran: "BANK-" + Guid.NewGuid().ToString("N"));

        using var scope = factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var first = await payments.ConfirmPaymentAsync(tran, Callback("ipn", tran, val));
        var second = await payments.ConfirmPaymentAsync(tran, Callback("success", tran, val));

        Assert.True(first.Success);
        Assert.False(first.AlreadyProcessed);
        Assert.True(second.Success);
        Assert.True(second.AlreadyProcessed);
        Assert.Equal(1, handler.Calls.GetValueOrDefault(paymentId));
    }

    // ---- Property status recompute -------------------------------------------------------------

    private async Task<PropertyStatus> RecomputeAsync(int propertyId)
    {
        using (var scope = _fx.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IBookingService>().RecomputePropertyStatusAsync(propertyId);
        }
        await using var check = _fx.NewContext();
        return (await check.Properties.AsNoTracking().SingleAsync(p => p.Id == propertyId)).Status;
    }

    private async Task SetBookingStatusAsync(int bookingId, BookingStatus status, DateTime? reservedUntil = null)
    {
        await using var ctx = _fx.NewContext();
        var b = await ctx.Bookings.SingleAsync(x => x.Id == bookingId);
        b.Status = status;
        b.ReservedUntil = reservedUntil;
        await ctx.SaveChangesAsync();
    }

    [SqlFact]
    public async Task Property_status_follows_booking_and_lease_state()
    {
        int propertyId;
        string userId;
        int bookingId;
        await using (var ctx = _fx.NewContext())
        {
            userId = await SqlData.AddUserAsync(ctx);
            propertyId = await SqlData.AddPropertyAsync(ctx);
            bookingId = (await SqlData.AddBookingAsync(ctx, propertyId, userId, BookingStatus.Cancelled)).Id;
        }

        // Only a cancelled booking: still available.
        Assert.Equal(PropertyStatus.Available, await RecomputeAsync(propertyId));

        // Unpaid booking with a live hold: reserved until the hold ends.
        var hold = DateTime.UtcNow.AddHours(2);
        await SetBookingStatusAsync(bookingId, BookingStatus.Pending, hold);
        Assert.Equal(PropertyStatus.Reserved, await RecomputeAsync(propertyId));
        await using (var check = _fx.NewContext())
        {
            var p = await check.Properties.AsNoTracking().SingleAsync(x => x.Id == propertyId);
            Assert.NotNull(p.ReservedUntil);
            Assert.True(Math.Abs((p.ReservedUntil!.Value - hold).TotalSeconds) < 5);
        }

        // Expired hold: released.
        await SetBookingStatusAsync(bookingId, BookingStatus.Pending, DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(PropertyStatus.Available, await RecomputeAsync(propertyId));

        // Deposit paid: reserved with no expiry.
        await SetBookingStatusAsync(bookingId, BookingStatus.DepositPaid);
        Assert.Equal(PropertyStatus.Reserved, await RecomputeAsync(propertyId));
        await using (var check = _fx.NewContext())
        {
            Assert.Null((await check.Properties.AsNoTracking().SingleAsync(x => x.Id == propertyId)).ReservedUntil);
        }

        // Fully paid: sold.
        await SetBookingStatusAsync(bookingId, BookingStatus.Paid);
        Assert.Equal(PropertyStatus.Sold, await RecomputeAsync(propertyId));

        // Cancelled again: back on the market.
        await SetBookingStatusAsync(bookingId, BookingStatus.Cancelled);
        Assert.Equal(PropertyStatus.Available, await RecomputeAsync(propertyId));

        // An active lease: rented.
        await using (var ctx = _fx.NewContext())
        {
            ctx.Leases.Add(new Lease
            {
                PropertyId = propertyId,
                TenantUserId = userId,
                StartDate = DateTime.UtcNow.AddMonths(-1),
                MonthlyRent = 15_000m,
                Status = LeaseStatus.Active,
            });
            await ctx.SaveChangesAsync();
        }
        Assert.Equal(PropertyStatus.Rented, await RecomputeAsync(propertyId));

        // Lease ended: available again.
        await using (var ctx = _fx.NewContext())
        {
            var lease = await ctx.Leases.SingleAsync(l => l.PropertyId == propertyId);
            lease.Status = LeaseStatus.Ended;
            await ctx.SaveChangesAsync();
        }
        Assert.Equal(PropertyStatus.Available, await RecomputeAsync(propertyId));
    }

    [SqlFact]
    public async Task Property_status_recompute_for_an_unknown_property_is_harmless()
    {
        using var scope = _fx.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IBookingService>().RecomputePropertyStatusAsync(int.MaxValue);
    }
}
