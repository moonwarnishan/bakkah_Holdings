using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.Leads.Capture;

/// <summary>
/// Runs the idempotent Consult / Contact to Lead migration once shortly after start (under a cross-instance lock). It is safe on
/// every start: rows that already became leads are skipped. Disable with configuration Leads:LegacyMigration:Enabled = false.
/// A database without the lead tables (migration not applied yet) only logs the failure type; the app keeps running.
/// </summary>
public sealed class LeadLegacyMigrationHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly BackgroundJobRunner _runner;
    private readonly IConfiguration _config;
    private readonly ILogger<LeadLegacyMigrationHostedService> _log;

    public LeadLegacyMigrationHostedService(IServiceScopeFactory scopes, BackgroundJobRunner runner, IConfiguration config,
        ILogger<LeadLegacyMigrationHostedService> log)
    {
        _scopes = scopes;
        _runner = runner;
        _config = config;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(_config["Leads:LegacyMigration:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            // Let the app, the migrations and the seeder finish first.
            await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);

            await _runner.RunAsync("leads.legacy-migration", async ct =>
            {
                using var scope = _scopes.CreateScope();
                var migrator = scope.ServiceProvider.GetRequiredService<ILeadLegacyMigrator>();
                var r = await migrator.MigrateAsync(ct);
                return r.ConsultsImported + r.ContactsImported + r.MergedIntoExisting;
            }, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
        catch (Exception ex)
        {
            _log.LogError("Legacy lead migration did not run: {Type}", ex.GetType().Name);
        }
    }
}
