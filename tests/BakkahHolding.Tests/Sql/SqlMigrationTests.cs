using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace BakkahHolding.Tests.Sql;

/// <summary>Real SQL Server: migrations apply from scratch and the model matches the last migration snapshot.</summary>
public class SqlMigrationTests
{
    [SqlFact]
    public async Task Migrations_apply_cleanly_to_an_empty_database()
    {
        await using var db = await SqlTestDatabase.CreateAsync();

        await using (var ctx = db.NewContext())
        {
            Assert.Empty(await ctx.Database.GetAppliedMigrationsAsync());
            var all = ctx.Database.GetMigrations().ToList();
            Assert.NotEmpty(all);

            await ctx.Database.MigrateAsync();

            var applied = (await ctx.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.Equal(all, applied);
            Assert.Empty(await ctx.Database.GetPendingMigrationsAsync());
        }

        // A second run is a no-op (this is what happens on every application restart).
        await using (var again = db.NewContext())
        {
            await again.Database.MigrateAsync();
            Assert.Empty(await again.Database.GetPendingMigrationsAsync());
        }
    }

    [SqlFact]
    public async Task Model_has_no_pending_changes_after_migrating()
    {
        await using var db = await SqlTestDatabase.CreateAsync();
        await db.MigrateAsync();

        await using var ctx = db.NewContext();
        Assert.False(ctx.Database.HasPendingModelChanges(),
            "The EF model differs from the last migration snapshot: add a migration for the missing change.");
    }

    [SqlFact]
    public async Task Core_tables_exist_after_migrating()
    {
        await using var db = await SqlTestDatabase.CreateAsync();
        await db.MigrateAsync();

        await using var ctx = db.NewContext();
        // Touching each set proves the table and its columns match the model.
        Assert.Equal(0, await ctx.Payments.CountAsync());
        Assert.Equal(0, await ctx.PaymentLedgerEntries.CountAsync());
        Assert.Equal(0, await ctx.Bookings.CountAsync());
        Assert.Equal(0, await ctx.InstallmentPlans.CountAsync());
        Assert.Equal(0, await ctx.Installments.CountAsync());
        Assert.Equal(0, await ctx.Leases.CountAsync());
        Assert.Equal(0, await ctx.RentInvoices.CountAsync());
        Assert.Equal(0, await ctx.Users.CountAsync());
        Assert.Equal(0, await ctx.Roles.CountAsync());
    }
}
