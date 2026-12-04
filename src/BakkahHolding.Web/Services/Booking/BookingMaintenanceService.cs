using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.BookingJobs;

/// <summary>
/// Background maintenance for bookings and installments: expires unpaid bookings past their hold (releasing the
/// property), marks past-due installments Overdue (with the configured late fee) and emails reminders.
/// Each pass is isolated: one failing step never stops the others or the host, and the whole pass holds a
/// cross-instance job lock so only one app instance runs it.
/// </summary>
public sealed class BookingMaintenanceService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ReminderInterval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BookingMaintenanceService> _log;
    private readonly BackgroundJobRunner _runner;
    private DateTime _lastReminderRun = DateTime.MinValue;

    public BookingMaintenanceService(IServiceScopeFactory scopes, ILogger<BookingMaintenanceService> log, BackgroundJobRunner runner)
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
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    /// <summary>One pass. Public so tests and admins can trigger it without waiting for the timer.</summary>
    public Task RunOnceAsync(CancellationToken ct) => _runner.RunAsync("booking-maintenance", RunCoreAsync, ct);

    private async Task<int> RunCoreAsync(CancellationToken ct)
    {
        var total = 0;
        using var scope = _scopes.CreateScope();
        var sp = scope.ServiceProvider;

        try
        {
            var expired = await sp.GetRequiredService<IBookingService>().ExpireStaleAsync(ct);
            total += expired;
            if (expired > 0) _log.LogInformation("Expired {Count} unpaid booking(s).", expired);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Booking expiry failed.");
        }

        try
        {
            var overdue = await sp.GetRequiredService<IInstallmentService>().MarkOverdueAsync(DateTime.UtcNow, ct);
            total += overdue;
            if (overdue > 0) _log.LogInformation("Marked {Count} installment(s) overdue.", overdue);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Marking overdue installments failed.");
        }

        if (DateTime.UtcNow - _lastReminderRun >= ReminderInterval)
        {
            try
            {
                var sent = await sp.GetRequiredService<InstallmentReminderService>().SendDueRemindersAsync(DateTime.UtcNow, ct);
                _lastReminderRun = DateTime.UtcNow;
                total += sent;
                if (sent > 0) _log.LogInformation("Sent {Count} installment reminder(s).", sent);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError(ex, "Installment reminders failed.");
            }
        }

        return total;
    }
}
