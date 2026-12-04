using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.LeadJobs;

/// <summary>
/// Every five minutes: first-response SLA breaches and escalations, then stale-lead alerts (job lock name "leads.sla").
/// All thresholds default to 0 (off): the service methods return immediately and nothing is written.
/// </summary>
public sealed class LeadSlaMonitorService : BackgroundService
{
    public const string JobName = "leads.sla";

    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(70);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LeadSlaMonitorService> _log;
    private readonly BackgroundJobRunner _runner;

    public LeadSlaMonitorService(IServiceScopeFactory scopes, ILogger<LeadSlaMonitorService> log, BackgroundJobRunner runner)
    {
        _scopes = scopes;
        _log = log;
        _runner = runner;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                _log.LogError("Lead SLA monitor loop error: {Type}", ex.GetType().Name);
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>One pass. Public so tests and admins can trigger it without waiting for the timer.</summary>
    public Task<int> RunOnceAsync(CancellationToken ct) => _runner.RunAsync(JobName, RunCoreAsync, ct);

    private async Task<int> RunCoreAsync(CancellationToken ct)
    {
        var total = 0;
        using var scope = _scopes.CreateScope();
        var sla = scope.ServiceProvider.GetRequiredService<ILeadSlaService>();
        var now = DateTime.UtcNow;

        try
        {
            total += await sla.ProcessSlaAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Lead SLA pass failed: {Type}", ex.GetType().Name);
        }

        try
        {
            total += await sla.ProcessStaleAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Lead stale pass failed: {Type}", ex.GetType().Name);
        }

        return total;
    }
}
