using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services.Payments;

/// <summary>
/// Safety net for lost callbacks: every few minutes asks the gateway about payments that are still Pending
/// (success redirect never arrived, IPN missed) and confirms, fails or expires them. Confirmation is idempotent,
/// so running alongside the redirect and IPN endpoints is safe. Each pass holds a cross-instance job lock so only
/// one app instance reconciles at a time.
/// </summary>
public sealed class PaymentReconciliationService : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(3);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PaymentReconciliationService> _log;
    private readonly BackgroundJobRunner _runner;

    public PaymentReconciliationService(IServiceScopeFactory scopes, ILogger<PaymentReconciliationService> log, BackgroundJobRunner runner)
    {
        _scopes = scopes;
        _log = log;
        _runner = runner;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);
                await Task.Delay(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
    }

    /// <summary>One reconciliation pass in its own scope under the cross-instance lock. Never throws (other than cancellation).</summary>
    public Task<int> RunOnceAsync(CancellationToken ct) => _runner.RunAsync("payment-reconciliation", async token =>
    {
        using var scope = _scopes.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var changed = await payments.ReconcilePendingAsync(token);
        if (changed > 0) _log.LogInformation("Payment reconciliation updated {Count} payment(s)", changed);
        return changed;
    }, ct);
}
