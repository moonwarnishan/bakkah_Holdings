using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Playwright;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.UiTests;

/// <summary>The real web application, hosted on a real Kestrel port (not TestServer) so a browser can talk to it.</summary>
public sealed class UiWebFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            // The tests seed the database explicitly; the application's own background workers (mail polling,
            // thumbnail backfill, database initializer) must not run against the throwaway database.
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                                  && d.ImplementationType?.Namespace?.StartsWith("BakkahHolding", StringComparison.Ordinal) == true).ToList())
            {
                services.Remove(d);
            }
        });
    }
}

/// <summary>
/// Shared by every UI test (one collection): a throwaway SQL Server database, the app on a Kestrel port,
/// one Chromium instance and the seeded users. Does nothing when <see cref="UiEnvironment.SkipReason"/> is set.
/// </summary>
public sealed class UiFixture : IAsyncLifetime
{
    public const string LimitedEmail = "ui.limited@bakkahholdings.test";
    public const string LimitedPassword = "Ui-Limited-Pass-123!";
    public const string LimitedRole = "UiLimitedRole";

    private UiWebFactory? _factory;
    private IPlaywright? _playwright;
    private string? _databaseName;

    public IBrowser Browser { get; private set; } = null!;
    public string BaseUrl { get; private set; } = "";
    public string AdminEmail => AppConstants.DefaultAdmin.Email;
    public string AdminPassword => UiEnvironment.AdminPassword;

    public async Task InitializeAsync()
    {
        if (UiEnvironment.SkipReason != null) return;

        _databaseName = "bakkah_uitests_" + Guid.NewGuid().ToString("N")[..12];

        // Minimal hosting reads configuration while Program.cs runs, so environment variables are the most
        // reliable way to inject test configuration (same approach as the integration test project).
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", UiEnvironment.BuildConnectionString(_databaseName));
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "false");
        Environment.SetEnvironmentVariable("Database__SeedOnStartup", "false");
        Environment.SetEnvironmentVariable("Seed__AdminPassword", UiEnvironment.AdminPassword);
        Environment.SetEnvironmentVariable("Seed__Demo", "true");
        Environment.SetEnvironmentVariable("AllowedHosts", "*");
        Environment.SetEnvironmentVariable("RateLimiting__Enabled", "false");

        await ExecuteOnMasterAsync($"CREATE DATABASE [{_databaseName}]");

        _factory = new UiWebFactory();
        _factory.UseKestrel(0); // dynamic port
        _factory.StartServer();

        await DataSeeder.SeedDataAsync(_factory.Services, runMigrations: true, runSeeding: true);
        await CreateLimitedUserAsync();

        var server = _factory.Services.GetRequiredService<IServer>();
        var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseUrl = address.Replace("[::]", "127.0.0.1").Replace("0.0.0.0", "127.0.0.1").TrimEnd('/');

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        try { if (Browser != null) await Browser.CloseAsync(); } catch { /* best effort */ }
        _playwright?.Dispose();
        if (_factory != null) await _factory.DisposeAsync();

        if (_databaseName != null)
        {
            try
            {
                SqlConnection.ClearAllPools();
                await ExecuteOnMasterAsync(
                    $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END");
            }
            catch
            {
                // a leftover throwaway database is harmless; never fail the run because of cleanup
            }
        }
    }

    /// <summary>Opens a fresh browser context + page (own cookies, storage and console collector).</summary>
    public async Task<UiSession> NewSessionAsync(int width = 1280, int height = 900, ColorScheme scheme = ColorScheme.Light)
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = height },
            ColorScheme = scheme,
            IgnoreHTTPSErrors = true
        });
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(20_000);
        return new UiSession(this, context, page);
    }

    private async Task CreateLimitedUserAsync()
    {
        using var scope = _factory!.Services.CreateScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        if (!await roles.RoleExistsAsync(LimitedRole))
        {
            var created = await roles.CreateAsync(new IdentityRole(LimitedRole));
            if (!created.Succeeded) throw new InvalidOperationException("Could not create the limited test role.");
        }

        var role = (await roles.FindByNameAsync(LimitedRole))!;
        foreach (var key in new[] { Permissions.Dashboard.View, Permissions.Team.View })
        {
            await roles.AddClaimAsync(role, new Claim(RoleNames.PermissionClaimType, key));
        }

        var user = new ApplicationUser
        {
            UserName = LimitedEmail,
            Email = LimitedEmail,
            FirstName = "Limited",
            LastName = "Tester",
            EmailConfirmed = true
        };
        var result = await users.CreateAsync(user, LimitedPassword);
        if (!result.Succeeded) throw new InvalidOperationException("Could not create the limited test user.");
        await users.AddToRoleAsync(user, LimitedRole);
    }

    private static async Task ExecuteOnMasterAsync(string sql)
    {
        await using var connection = new SqlConnection(UiEnvironment.BuildMasterConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class UiCollection : ICollectionFixture<UiFixture>
{
    public const string Name = "ui";
}
