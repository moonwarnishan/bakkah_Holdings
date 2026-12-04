using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>
/// T3 shared arrange helpers: a seeded in-process app with its own EF InMemory database, one DI scope,
/// and small builders for users, properties and settled payments. Each env is isolated from every other test.
/// </summary>
internal sealed class T3Env : IDisposable
{
    private readonly BakkahWebFactory _factory;

    private T3Env(BakkahWebFactory factory, IServiceScope scope)
    {
        _factory = factory;
        Scope = scope;
    }

    public IServiceScope Scope { get; }
    public IServiceProvider Sp => Scope.ServiceProvider;
    public ApplicationDbContext Db => Sp.GetRequiredService<ApplicationDbContext>();

    public static async Task<T3Env> CreateAsync(
        string depositPercent = "0", string tenures = "", string lateFixed = "0", string latePercent = "0", int graceDays = 0)
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var env = new T3Env(factory, factory.Services.CreateScope());
        await env.Sp.GetRequiredService<ISiteSettings>().SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.DepositPercent] = depositPercent,
            [SettingKeys.Payment.EmiTenures] = tenures,
            [SettingKeys.Payment.LateFeeFixed] = lateFixed,
            [SettingKeys.Payment.LateFeePercent] = latePercent,
            [SettingKeys.Payment.GraceDays] = graceDays.ToString(),
        });
        return env;
    }

    public void Dispose()
    {
        Scope.Dispose();
        _factory.Dispose();
    }

    public async Task<string> NewUserAsync(string name, string? role = null)
    {
        var users = Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            UserName = name + Guid.NewGuid().ToString("N")[..6],
            Email = name + Guid.NewGuid().ToString("N")[..6] + "@example.test",
            FirstName = name,
            LastName = "Test"
        };
        var created = await users.CreateAsync(user);
        Assert.True(created.Succeeded, string.Join(";", created.Errors.Select(e => e.Description)));
        if (role != null)
        {
            if (!await Sp.GetRequiredService<RoleManager<IdentityRole>>().RoleExistsAsync(role))
                await Sp.GetRequiredService<RoleManager<IdentityRole>>().CreateAsync(new IdentityRole(role));
            var inRole = await users.AddToRoleAsync(user, role);
            Assert.True(inRole.Succeeded, string.Join(";", inRole.Errors.Select(e => e.Description)));
        }
        return user.Id;
    }

    public async Task<Property> NewPropertyAsync(decimal price = 1_000_000m, PropertyStatus status = PropertyStatus.Available)
    {
        var property = new Property
        {
            Title = "T3 Property " + Guid.NewGuid().ToString("N")[..6],
            Slug = "t3-" + Guid.NewGuid().ToString("N")[..8],
            Price = price,
            IsActive = true,
            IsVerified = true,
            Status = status
        };
        Db.Properties.Add(property);
        await Db.SaveChangesAsync();
        return property;
    }

    public async Task<PropertyStatus> StatusOfAsync(int propertyId)
    {
        Db.ChangeTracker.Clear();
        return (await Db.Properties.AsNoTracking().SingleAsync(p => p.Id == propertyId)).Status;
    }

    public static CreateBookingRequest BookingRequest(int propertyId, string userId, BookingPaymentMode mode, int? tenure = null, decimal? down = null) =>
        new(propertyId, userId, mode, "Test Buyer", "01712345678", "buyer@example.test", null, tenure, down);

    /// <summary>Stores a Paid payment row and runs the matching settlement handler, as the payments module does.</summary>
    public async Task<Payment> SettleAsync(PaymentPurposeType purpose, int refId, decimal amount, string userId, PaymentStatus status = PaymentStatus.Paid)
    {
        var payment = new Payment
        {
            TranId = "T3-" + Guid.NewGuid().ToString("N")[..14],
            PurposeType = purpose,
            PurposeRefId = refId,
            UserId = userId,
            Amount = amount,
            Currency = "BDT",
            Status = status,
            PaidAt = status == PaymentStatus.Paid ? DateTime.UtcNow : null
        };
        Db.Payments.Add(payment);
        await Db.SaveChangesAsync();
        await NotifyAsync(payment, status);
        return payment;
    }

    public async Task NotifyAsync(Payment payment, PaymentStatus status)
    {
        var settlement = new PaymentSettlement(payment.Id, payment.TranId, payment.PurposeType, payment.PurposeRefId,
            payment.Amount, payment.Currency, payment.UserId, status);
        var handler = Sp.GetServices<IPaymentSettlementHandler>().Single(h => h.Purpose == payment.PurposeType);
        await handler.HandleAsync(settlement);
    }

    public async Task<Lease> NewLeaseAsync(int propertyId, string tenantId, LeaseStatus status, DateTime start,
        decimal rent = 1000m, int dueDay = 5, DateTime? end = null, int? grace = null, decimal? fixedFee = null, decimal? percent = null)
    {
        var lease = new Lease
        {
            PropertyId = propertyId, TenantUserId = tenantId, StartDate = start, EndDate = end, MonthlyRent = rent,
            SecurityDeposit = 0m, DueDay = dueDay, GraceDaysOverride = grace, LateFeeFixedOverride = fixedFee,
            LateFeePercentOverride = percent, Status = status
        };
        Db.Leases.Add(lease);
        await Db.SaveChangesAsync();
        return lease;
    }

    public async Task<RentInvoice> NewInvoiceAsync(int leaseId, DateTime due, decimal amount = 1000m)
    {
        var invoice = new RentInvoice
        {
            InvoiceNo = "RI-T3-" + Guid.NewGuid().ToString("N")[..10],
            LeaseId = leaseId,
            PeriodStart = new DateTime(due.Year, due.Month, 1),
            PeriodEnd = new DateTime(due.Year, due.Month, 1).AddMonths(1).AddDays(-1),
            DueDate = due,
            Amount = amount
        };
        Db.RentInvoices.Add(invoice);
        await Db.SaveChangesAsync();
        return invoice;
    }
}
