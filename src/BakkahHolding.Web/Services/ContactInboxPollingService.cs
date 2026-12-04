using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services;

/// <summary>
/// Checks the mailbox every few minutes for visitors' answers to contact replies
/// (only does anything once IMAP is enabled in Admin → Settings → Email).
/// Interval: ContactInbox:PollMinutes (default 5). Each cycle runs under the cross-instance job lock.
/// </summary>
public sealed class ContactInboxPollingService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ContactInboxPollingService> _logger;
    private readonly TimeSpan _interval;
    private readonly BackgroundJobRunner _runner;

    public ContactInboxPollingService(IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<ContactInboxPollingService> logger, BackgroundJobRunner runner)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _runner = runner;
        _interval = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("ContactInbox:PollMinutes", 5), 1, 120));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let start-up (migrations, seeding) finish first.
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(_interval);
        do
        {
            try
            {
                await _runner.RunAsync("contact-inbox", SyncAsync, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private async Task<int> SyncAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var inbox = scope.ServiceProvider.GetRequiredService<IContactInboxService>();
        var result = await inbox.SyncAsync(ct);
        if (result.Enabled && !result.Success)
        {
            _logger.LogWarning("Contact inbox check failed: {Error}", result.Error);
        }
        return 0;
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
