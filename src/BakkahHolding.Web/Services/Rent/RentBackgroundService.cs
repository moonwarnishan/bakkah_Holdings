using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.Rent;

/// <summary>
/// Hourly rent housekeeping: end expired leases, create the month's invoices (idempotent per lease+period),
/// apply grace/late fees and send configured reminders. Every step is idempotent so overlapping runs are harmless,
/// and each cycle additionally holds a cross-instance job lock so only one app instance runs it.
/// </summary>
public sealed class RentBackgroundService : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<RentBackgroundService> _logger;
    private readonly BackgroundJobRunner _runner;

    public RentBackgroundService(IServiceScopeFactory scopes, ILogger<RentBackgroundService> logger, BackgroundJobRunner runner)
    {
        _scopes = scopes;
        _logger = logger;
        _runner = runner;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One cycle under the cross-instance lock. Never throws (other than cancellation).</summary>
    internal Task RunOnceAsync(CancellationToken ct) => _runner.RunAsync("rent", RunCoreAsync, ct);

    private async Task<int> RunCoreAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var support = scope.ServiceProvider.GetRequiredService<IRentSupportService>();
        var invoices = scope.ServiceProvider.GetRequiredService<IRentInvoiceService>();
        var now = DateTime.UtcNow;

        var ended = await support.EndExpiredLeasesAsync(now, ct);
        var created = await invoices.GenerateDueInvoicesAsync(now, ct);
        var lateFees = await invoices.ApplyLateFeesAsync(now, ct);
        var reminders = await invoices.SendRemindersAsync(now, ct);

        var total = ended + created + lateFees + reminders;
        if (total > 0)
            _logger.LogInformation("Rent run: {Ended} leases ended, {Created} invoices created, {Late} late-fee updates, {Reminders} reminders sent.",
                ended, created, lateFees, reminders);
        return total;
    }
}
