using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests.Infrastructure;

/// <summary>
/// Boots the real web application in-process with an EF InMemory database and without start-up background
/// work (migrations, mail polling, thumbnail backfill). Use <see cref="SeedAsync"/> to run the production seed.
/// Each factory instance gets its own database name, so tests do not share state.
/// </summary>
public sealed class BakkahWebFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = "bakkah-tests-" + Guid.NewGuid().ToString("N");
    private readonly bool _demo;

    public BakkahWebFactory() : this(false) { }

    private BakkahWebFactory(bool demoSeed) => _demo = demoSeed;

    /// <summary>Factory whose seed also runs the demo seed (Seed:Demo = true).</summary>
    public static BakkahWebFactory WithDemoSeed() => new(true);

    static BakkahWebFactory()
    {
        // Minimal hosting reads configuration while Program.cs runs, so environment variables are the
        // most reliable way to inject test configuration. None of these values is a real secret.
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Server=(local);Database=BakkahTestsNotUsed;Trusted_Connection=True;TrustServerCertificate=True");
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "false");
        Environment.SetEnvironmentVariable("Database__SeedOnStartup", "false");
        Environment.SetEnvironmentVariable("Seed__AdminPassword", "Test-Admin-Pass-123");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        if (_demo) builder.UseSetting("Seed:Demo", "true");

        builder.ConfigureServices(services =>
        {
            // Replace SQL Server with InMemory
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions>();
            foreach (var d in services.Where(d => d.ServiceType.IsGenericType
                         && d.ServiceType.GetGenericArguments().Any(a => a == typeof(ApplicationDbContext))).ToList())
            {
                services.Remove(d);
            }
            services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(_dbName));

            // No start-up work: tests seed explicitly
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                services.Remove(d);
            }
        });
    }

    /// <summary>
    /// Runs the production seed (roles, permissions, settings, menus, pages), plus the demo seed when the
    /// factory was created with demoSeed = true.
    /// </summary>
    public Task SeedAsync() => DataSeeder.SeedDataAsync(Services, runMigrations: false, runSeeding: true);
}
