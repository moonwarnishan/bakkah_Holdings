using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests.Sql;

/// <summary>Row factories shared by the SQL Server tests. Every call returns unique keys.</summary>
public static class SqlData
{
    public static async Task<string> AddUserAsync(ApplicationDbContext ctx)
    {
        var id = Guid.NewGuid().ToString();
        var name = "sqltest-" + id[..8] + "@example.test";
        ctx.Users.Add(new ApplicationUser
        {
            Id = id,
            UserName = name,
            NormalizedUserName = name.ToUpperInvariant(),
            Email = name,
            NormalizedEmail = name.ToUpperInvariant(),
            FirstName = "Sql",
            LastName = "Test",
            SecurityStamp = Guid.NewGuid().ToString(),
        });
        await ctx.SaveChangesAsync();
        return id;
    }

    public static async Task<int> AddPropertyAsync(ApplicationDbContext ctx, PropertyStatus status = PropertyStatus.Available)
    {
        var p = new Property
        {
            Title = "SQL test property",
            Slug = "sql-test-" + Guid.NewGuid().ToString("N"),
            Price = 1_000_000m,
            Status = status,
        };
        ctx.Properties.Add(p);
        await ctx.SaveChangesAsync();
        return p.Id;
    }

    public static async Task<Booking> AddBookingAsync(ApplicationDbContext ctx, int propertyId, string userId,
        BookingStatus status = BookingStatus.Pending, DateTime? reservedUntil = null)
    {
        var b = new Booking
        {
            ReferenceNo = "BK-" + Guid.NewGuid().ToString("N")[..12],
            PropertyId = propertyId,
            UserId = userId,
            Status = status,
            TotalPrice = 1_000_000m,
            DepositPercent = 10m,
            DepositAmount = 100_000m,
            ReservedUntil = reservedUntil,
        };
        ctx.Bookings.Add(b);
        await ctx.SaveChangesAsync();
        return b;
    }

    public static Payment NewPayment(string? tranId = null, decimal amount = 100m) => new()
    {
        TranId = tranId ?? "TRN-" + Guid.NewGuid().ToString("N"),
        PurposeType = PaymentPurposeType.Service,
        PurposeRefId = 1,
        Amount = amount,
        Currency = "BDT",
        Status = PaymentStatus.Pending,
        Method = PaymentMethod.SslCommerz,
    };

    /// <summary>Asserts the save failed because of a SQL Server unique index / constraint violation (2601 / 2627).</summary>
    public static async Task AssertUniqueViolationAsync(Func<Task> save)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(save);
        var sql = Assert.IsType<SqlException>(ex.GetBaseException());
        Assert.Contains(sql.Number, new[] { 2601, 2627 });
    }

    public static async Task<(bool IsUnique, string Filter)> IndexInfoAsync(ApplicationDbContext ctx, string table, string index)
    {
        var unique = await ctx.Database
            .SqlQueryRaw<int>($"SELECT CAST(is_unique AS int) AS [Value] FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.{table}') AND name = N'{index}'")
            .ToListAsync();
        Assert.True(unique.Count == 1, $"Index {index} on {table} does not exist.");
        var filter = await ctx.Database
            .SqlQueryRaw<string>($"SELECT ISNULL(filter_definition, N'') AS [Value] FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.{table}') AND name = N'{index}'")
            .ToListAsync();
        return (unique[0] == 1, filter[0]);
    }
}

/// <summary>Unique and filtered indexes, concurrency tokens and the append-only ledger, on a real SQL Server.</summary>
public class SqlConstraintTests : IClassFixture<SqlDbFixture>
{
    private readonly SqlDbFixture _fx;

    public SqlConstraintTests(SqlDbFixture fx) => _fx = fx;

    // ---- Payment indexes -----------------------------------------------------------------------

    [SqlFact]
    public async Task Payment_TranId_is_unique()
    {
        var tran = "TRN-" + Guid.NewGuid().ToString("N");
        await using (var ctx = _fx.NewContext())
        {
            ctx.Payments.Add(SqlData.NewPayment(tran));
            await ctx.SaveChangesAsync();
        }

        await using var dup = _fx.NewContext();
        dup.Payments.Add(SqlData.NewPayment(tran));
        await SqlData.AssertUniqueViolationAsync(() => dup.SaveChangesAsync());

        var (isUnique, _) = await SqlData.IndexInfoAsync(dup, "Payments", "IX_Payments_TranId");
        Assert.True(isUnique);
    }

    [SqlFact]
    public async Task Payment_ValId_and_BankTranId_indexes_are_filtered_to_non_null_values()
    {
        await using var ctx = _fx.NewContext();

        var (_, valFilter) = await SqlData.IndexInfoAsync(ctx, "Payments", "IX_Payments_ValId");
        var (_, bankFilter) = await SqlData.IndexInfoAsync(ctx, "Payments", "IX_Payments_BankTranId");
        Assert.Contains("[ValId] IS NOT NULL", valFilter);
        Assert.Contains("[BankTranId] IS NOT NULL", bankFilter);

        // Many pending payments have no gateway reference yet: NULLs must never collide.
        ctx.Payments.AddRange(SqlData.NewPayment(), SqlData.NewPayment(), SqlData.NewPayment());
        await ctx.SaveChangesAsync();
    }

    [SqlFact]
    public async Task Payment_ValId_and_BankTranId_uniqueness_matches_the_index_definition()
    {
        await using var setup = _fx.NewContext();
        var (valUnique, _) = await SqlData.IndexInfoAsync(setup, "Payments", "IX_Payments_ValId");
        var (bankUnique, _) = await SqlData.IndexInfoAsync(setup, "Payments", "IX_Payments_BankTranId");

        var val = "VAL-" + Guid.NewGuid().ToString("N");
        var bank = "BANK-" + Guid.NewGuid().ToString("N");
        var first = SqlData.NewPayment();
        first.ValId = val;
        first.BankTranId = bank;
        setup.Payments.Add(first);
        await setup.SaveChangesAsync();

        // Same ValId on a second payment.
        await using (var c1 = _fx.NewContext())
        {
            var p = SqlData.NewPayment();
            p.ValId = val;
            c1.Payments.Add(p);
            if (valUnique) await SqlData.AssertUniqueViolationAsync(() => c1.SaveChangesAsync());
            else await c1.SaveChangesAsync();
        }

        // Same BankTranId on a third payment.
        await using (var c2 = _fx.NewContext())
        {
            var p = SqlData.NewPayment();
            p.BankTranId = bank;
            c2.Payments.Add(p);
            if (bankUnique) await SqlData.AssertUniqueViolationAsync(() => c2.SaveChangesAsync());
            else await c2.SaveChangesAsync();
        }
    }

    // ---- Rent invoice and installment indexes --------------------------------------------------

    [SqlFact]
    public async Task Rent_invoice_is_unique_per_lease_and_month()
    {
        await using var ctx = _fx.NewContext();
        var user = await SqlData.AddUserAsync(ctx);
        var propertyId = await SqlData.AddPropertyAsync(ctx);
        var lease = new Lease { PropertyId = propertyId, TenantUserId = user, StartDate = new DateTime(2026, 1, 1), MonthlyRent = 20_000m, Status = LeaseStatus.Active };
        ctx.Leases.Add(lease);
        await ctx.SaveChangesAsync();

        var month = new DateTime(2026, 3, 1);
        RentInvoice Invoice(DateTime start) => new()
        {
            InvoiceNo = "INV-" + Guid.NewGuid().ToString("N")[..16],
            LeaseId = lease.Id,
            PeriodStart = start,
            PeriodEnd = start.AddMonths(1).AddDays(-1),
            DueDate = start.AddDays(4),
            Amount = 20_000m,
        };

        ctx.RentInvoices.Add(Invoice(month));
        await ctx.SaveChangesAsync();

        await using var dup = _fx.NewContext();
        dup.RentInvoices.Add(Invoice(month));
        await SqlData.AssertUniqueViolationAsync(() => dup.SaveChangesAsync());

        // A different month for the same lease is fine.
        await using var next = _fx.NewContext();
        next.RentInvoices.Add(Invoice(month.AddMonths(1)));
        await next.SaveChangesAsync();
    }

    [SqlFact]
    public async Task Installment_number_is_unique_per_plan()
    {
        await using var ctx = _fx.NewContext();
        var user = await SqlData.AddUserAsync(ctx);
        var propertyId = await SqlData.AddPropertyAsync(ctx);
        var booking = await SqlData.AddBookingAsync(ctx, propertyId, user);
        var plan = new InstallmentPlan { BookingId = booking.Id, TotalAmount = 1_000_000m, FinancedAmount = 900_000m, TenureMonths = 12, StartDate = DateTime.UtcNow };
        ctx.InstallmentPlans.Add(plan);
        await ctx.SaveChangesAsync();

        ctx.Installments.Add(new Installment { InstallmentPlanId = plan.Id, Number = 1, DueDate = DateTime.UtcNow.AddMonths(1), Amount = 75_000m });
        await ctx.SaveChangesAsync();

        await using var dup = _fx.NewContext();
        dup.Installments.Add(new Installment { InstallmentPlanId = plan.Id, Number = 1, DueDate = DateTime.UtcNow.AddMonths(2), Amount = 75_000m });
        await SqlData.AssertUniqueViolationAsync(() => dup.SaveChangesAsync());

        await using var other = _fx.NewContext();
        other.Installments.Add(new Installment { InstallmentPlanId = plan.Id, Number = 2, DueDate = DateTime.UtcNow.AddMonths(2), Amount = 75_000m });
        await other.SaveChangesAsync();
    }

    [SqlFact]
    public async Task Booking_reference_is_unique()
    {
        await using var ctx = _fx.NewContext();
        var user = await SqlData.AddUserAsync(ctx);
        var propertyId = await SqlData.AddPropertyAsync(ctx);
        var booking = await SqlData.AddBookingAsync(ctx, propertyId, user);

        await using var dup = _fx.NewContext();
        dup.Bookings.Add(new Booking { ReferenceNo = booking.ReferenceNo, PropertyId = propertyId, UserId = user, TotalPrice = 1m });
        await SqlData.AssertUniqueViolationAsync(() => dup.SaveChangesAsync());
    }

    // ---- RowVersion / optimistic concurrency ---------------------------------------------------

    [SqlFact]
    public async Task Payment_RowVersion_changes_on_update_and_stale_write_is_rejected()
    {
        int id;
        await using (var seed = _fx.NewContext())
        {
            var p = SqlData.NewPayment();
            seed.Payments.Add(p);
            await seed.SaveChangesAsync();
            id = p.Id;
            Assert.NotNull(p.RowVersion);
        }

        await using var a = _fx.NewContext();
        await using var b = _fx.NewContext();
        var pa = await a.Payments.SingleAsync(p => p.Id == id);
        var pb = await b.Payments.SingleAsync(p => p.Id == id);
        var originalVersion = pa.RowVersion!.ToArray();

        // Worker A confirms the payment first.
        pa.Status = PaymentStatus.Paid;
        pa.PaidAt = DateTime.UtcNow;
        await a.SaveChangesAsync();
        Assert.NotEqual(originalVersion, pa.RowVersion);

        // Worker B still holds the old version and tries to mark it failed: it must lose.
        pb.Status = PaymentStatus.Failed;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());

        await using var check = _fx.NewContext();
        Assert.Equal(PaymentStatus.Paid, (await check.Payments.AsNoTracking().SingleAsync(p => p.Id == id)).Status);
    }

    [SqlFact]
    public async Task Booking_stale_write_is_rejected()
    {
        await using var ctx = _fx.NewContext();
        var user = await SqlData.AddUserAsync(ctx);
        var propertyId = await SqlData.AddPropertyAsync(ctx);
        var booking = await SqlData.AddBookingAsync(ctx, propertyId, user);

        await using var a = _fx.NewContext();
        await using var b = _fx.NewContext();
        var ba = await a.Bookings.SingleAsync(x => x.Id == booking.Id);
        var bb = await b.Bookings.SingleAsync(x => x.Id == booking.Id);

        ba.PaidAmount = 100_000m;
        await a.SaveChangesAsync();
        bb.PaidAmount = 50_000m;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());
    }

    // ---- Append-only ledger --------------------------------------------------------------------

    [SqlFact]
    public async Task Ledger_entries_can_be_appended_but_not_updated_or_deleted()
    {
        long id;
        await using (var ctx = _fx.NewContext())
        {
            var entry = new PaymentLedgerEntry
            {
                TranId = "TRN-" + Guid.NewGuid().ToString("N"),
                EntryType = LedgerEntryType.Paid,
                Direction = LedgerDirection.Credit,
                Amount = 250.75m,
                Currency = "BDT",
            };
            ctx.PaymentLedgerEntries.Add(entry);
            await ctx.SaveChangesAsync();
            id = entry.Id;
        }

        await using (var upd = _fx.NewContext())
        {
            var e = await upd.PaymentLedgerEntries.SingleAsync(x => x.Id == id);
            e.Amount = 1m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => upd.SaveChangesAsync());
        }

        await using (var del = _fx.NewContext())
        {
            var e = await del.PaymentLedgerEntries.SingleAsync(x => x.Id == id);
            del.PaymentLedgerEntries.Remove(e);
            await Assert.ThrowsAsync<InvalidOperationException>(() => del.SaveChangesAsync());
        }

        await using var check = _fx.NewContext();
        var stored = await check.PaymentLedgerEntries.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal(250.75m, stored.Amount); // decimal money survives the round trip
    }

    [SqlFact]
    public async Task Ledger_and_audit_rows_are_protected_by_a_database_trigger()
    {
        await using var ctx = _fx.NewContext();
        var triggers = await ctx.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE parent_id IN (OBJECT_ID(N'dbo.PaymentLedgerEntries'), OBJECT_ID(N'dbo.AuditLogs'))")
            .ToListAsync();
        Assert.True(triggers[0] >= 2);
    }

    [SqlFact]
    public async Task Money_columns_keep_two_decimal_places()
    {
        int id;
        await using (var ctx = _fx.NewContext())
        {
            var p = SqlData.NewPayment(amount: 1234.56m);
            p.StoreAmount = 1200.01m;
            ctx.Payments.Add(p);
            await ctx.SaveChangesAsync();
            id = p.Id;
        }

        await using var check = _fx.NewContext();
        var stored = await check.Payments.AsNoTracking().SingleAsync(p => p.Id == id);
        Assert.Equal(1234.56m, stored.Amount);
        Assert.Equal(1200.01m, stored.StoreAmount);
    }
}
