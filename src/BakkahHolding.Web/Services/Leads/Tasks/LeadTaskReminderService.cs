using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.LeadJobs;

/// <summary>
/// Every minute: sends due task reminders and overdue alerts (job lock name "leads.reminders"). The pass holds the
/// cross-instance job lock, never throws out of the loop (BackgroundJobRunner), and the two steps are isolated so one
/// failing step never blocks the other. Both steps are idempotent (they stamp ReminderSentAt / OverdueNotifiedAt first).
/// </summary>
public sealed class LeadTaskReminderService : BackgroundService
{
    public const string JobName = "leads.reminders";

    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LeadTaskReminderService> _log;
    private readonly BackgroundJobRunner _runner;

    public LeadTaskReminderService(IServiceScopeFactory scopes, ILogger<LeadTaskReminderService> log, BackgroundJobRunner runner)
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
                // BackgroundJobRunner already swallows job errors; this is the last line of defence for the loop.
                _log.LogError("Lead reminder loop error: {Type}", ex.GetType().Name);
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
        var tasks = scope.ServiceProvider.GetRequiredService<ILeadTaskService>();
        var now = DateTime.UtcNow;

        try
        {
            total += await tasks.ProcessRemindersAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Lead task reminders failed: {Type}", ex.GetType().Name);
        }

        try
        {
            total += await tasks.ProcessOverdueAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Lead overdue alerts failed: {Type}", ex.GetType().Name);
        }

        return total;
    }
}
