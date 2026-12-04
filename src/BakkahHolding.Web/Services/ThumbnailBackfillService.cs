using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Web.Services;

/// <summary>
/// One pass after start-up that creates card thumbnails ("thumb_*.webp") for property images
/// uploaded before thumbnails existed. New uploads get theirs at upload time.
/// Deliberately gentle for the shared IIS pool: one image at a time, a pause between images,
/// starts a few minutes after boot, and every later pass finds nothing to do (cheap file checks).
/// Runs under the cross-instance job lock and is idempotent (only images lacking a thumbnail are processed).
/// Never throws out of the service.
/// </summary>
public sealed class ThumbnailBackfillService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<ThumbnailBackfillService> _logger;
    private readonly BackgroundJobRunner _runner;

    public ThumbnailBackfillService(IServiceScopeFactory scopeFactory, IWebHostEnvironment env, ILogger<ThumbnailBackfillService> logger, BackgroundJobRunner runner)
    {
        _scopeFactory = scopeFactory;
        _env = env;
        _logger = logger;
        _runner = runner;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
            await _runner.RunAsync("thumbnail-backfill", BackfillAsync, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private async Task<int> BackfillAsync(CancellationToken stoppingToken)
    {
        var folder = Path.Combine(_env.WebRootPath, "images", "properties");
        if (!Directory.Exists(folder)) return 0;

        var pending = Directory.EnumerateFiles(folder, "*.webp")
            .Select(Path.GetFileName)
            .Where(n => n != null && !n.StartsWith("thumb_", StringComparison.OrdinalIgnoreCase)
                        && !File.Exists(Path.Combine(folder, "thumb_" + n)))
            .ToList();

        if (pending.Count == 0) return 0;
        _logger.LogInformation("Thumbnail backfill: {Count} property images without a card thumbnail", pending.Count);

        using var scope = _scopeFactory.CreateScope();
        var images = scope.ServiceProvider.GetRequiredService<IImageService>();

        var created = 0;
        foreach (var name in pending)
        {
            stoppingToken.ThrowIfCancellationRequested();
            if (images.EnsureThumbnail($"/images/properties/{name}")) created++;
            await Task.Delay(TimeSpan.FromMilliseconds(250), stoppingToken);
        }

        _logger.LogInformation("Thumbnail backfill finished: {Created}/{Count} created", created, pending.Count);
        return created;
    }
}
