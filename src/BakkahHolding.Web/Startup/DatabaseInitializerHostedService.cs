using Microsoft.EntityFrameworkCore;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.Startup;

/// <summary>
/// Runs EF Core migrations and data seeding in the background AFTER the web host has
/// started listening, instead of inline in Program.cs before the first request.
///
/// Why: on the shared IIS host the app pool is recycled daily. When that recycle happened
/// while SQL Server was slow or briefly unreachable, the old inline
/// <c>await DataSeeder.SeedDataAsync(...)</c> threw, the process died during start-up and
/// IIS answered every request with 500.30 (ANCM In-Process Start Failure) until someone
/// restarted the pool by hand. Enough start failures in a row also trip IIS Rapid-Fail
/// Protection, which stops the pool completely (the outage that logged nothing at all).
///
/// Nothing in here is allowed to escape as an unhandled exception: every attempt is wrapped,
/// failures are logged and retried with back-off, and after the last attempt the service just
/// records the failure for /health and gives up without touching the host.
/// </summary>
public sealed class DatabaseInitializerHostedService : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(120)
    };

    private readonly IServiceProvider _services;
    private readonly IConfiguration _configuration;
    private readonly DatabaseInitializationState _state;
    private readonly ILogger<DatabaseInitializerHostedService> _logger;

    public DatabaseInitializerHostedService(
        IServiceProvider services,
        IConfiguration configuration,
        DatabaseInitializationState state,
        ILogger<DatabaseInitializerHostedService> logger)
    {
        _services = services;
        _configuration = configuration;
        _state = state;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Return control to the host immediately so start-up completes and IIS sees a
        // healthy process; the actual work continues on the thread pool.
        await Task.Yield();

        bool runMigrations, runSeeding;
        try
        {
            runMigrations = _configuration.GetValue("Database:MigrateOnStartup", true);
            runSeeding = _configuration.GetValue("Database:SeedOnStartup", true);
        }
        catch (Exception ex)
        {
            // A malformed value must not become an unhandled BackgroundService exception
            // (the host's default behaviour for that is to stop the whole application).
            _logger.LogError(ex, "Invalid Database:MigrateOnStartup / SeedOnStartup setting; using defaults (true/true).");
            runMigrations = true;
            runSeeding = true;
        }

        if (!runMigrations && !runSeeding)
        {
            _logger.LogInformation("Database migration and seeding on start-up are both disabled by configuration.");
            _state.MarkSucceeded();
            return;
        }

        var maxAttempts = RetryDelays.Length + 1;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            _state.MarkRunning(attempt);

            try
            {
                _logger.LogInformation(
                    "Database initialization starting (attempt {Attempt}/{MaxAttempts}; migrate={Migrate}, seed={Seed}).",
                    attempt, maxAttempts, runMigrations, runSeeding);

                using var scope = _services.CreateScope();
                if (runMigrations) await GuardAgainstLegacyHistoryAsync(scope.ServiceProvider, stoppingToken);
                await DataSeeder.SeedDataAsync(scope.ServiceProvider, runMigrations, runSeeding);

                _state.MarkSucceeded();
                _logger.LogInformation("Database initialization completed successfully on attempt {Attempt}.", attempt);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Database initialization cancelled because the application is shutting down.");
                return;
            }
            catch (LegacyDatabaseException ex)
            {
                // Retrying cannot fix this: fail fast with an actionable message instead of serving 500s for minutes.
                _state.MarkFailed(ex.Message);
                _logger.LogCritical("{Message}", ex.Message);
                return;
            }
            catch (Exception ex)
            {
                _state.MarkFailed(ex.GetType().Name + ": " + ex.Message);

                if (attempt == maxAttempts)
                {
                    _logger.LogError(ex,
                        "Database initialization FAILED after {Attempts} attempts. The site keeps running, but migrations/seed data may be missing. Restart the app pool to retry.",
                        attempt);
                    return;
                }

                var delay = RetryDelays[attempt - 1];
                _logger.LogWarning(ex,
                    "Database initialization attempt {Attempt}/{MaxAttempts} failed. Retrying in {Delay}.",
                    attempt, maxAttempts, delay);

                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// A database created by an older migration history (before the history was squashed) cannot be upgraded by
    /// the current InitialCreate. Detect that up front. Set <c>Database:ResetLegacyDatabaseOnStartup</c> to true in
    /// Development to drop and recreate it automatically; never do that against data you need.
    /// </summary>
    private async Task GuardAgainstLegacyHistoryAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        if (!db.Database.IsRelational() || !await db.Database.CanConnectAsync(ct)) return;

        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        if (applied.Count == 0) return;
        var known = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var unknown = applied.Where(m => !known.Contains(m)).ToList();
        if (unknown.Count == 0) return;

        var env = services.GetRequiredService<IHostEnvironment>();
        if (env.IsDevelopment() && _configuration.GetValue("Database:ResetLegacyDatabaseOnStartup", false))
        {
            _logger.LogWarning("Legacy migration history found ({Count} unknown migrations); dropping and recreating the development database.", unknown.Count);
            await db.Database.EnsureDeletedAsync(ct);
            return;
        }

        throw new LegacyDatabaseException(
            $"The database was created by an older migration history ({unknown.Count} migration(s) are unknown to this build, for example '{unknown[0]}') and cannot be upgraded automatically. " +
            "Create a fresh database and re-run, or in Development set Database:ResetLegacyDatabaseOnStartup=true to recreate it (all data is lost).");
    }

    private sealed class LegacyDatabaseException(string message) : Exception(message);
}
