using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BakkahHolding.Application.Interfaces.Jobs;
using BakkahHolding.Infrastructure.Jobs;

namespace BakkahHolding.Web.Services.Jobs;

/// <summary>
/// Runs one background job cycle under a cross-instance lock. Never throws (except cancellation): a held lock
/// skips the cycle, a failure is logged (type only) and recorded for the health endpoint.
/// </summary>
public sealed class BackgroundJobRunner
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(1);

    private readonly IDistributedJobLock _lock;
    private readonly IJobRunTracker _tracker;
    private readonly ILogger<BackgroundJobRunner> _log;

    public BackgroundJobRunner(IDistributedJobLock jobLock, IJobRunTracker tracker, ILogger<BackgroundJobRunner> log)
    {
        _lock = jobLock;
        _tracker = tracker;
        _log = log;
    }

    /// <summary>Returns the number of items the cycle changed, or 0 when skipped or failed.</summary>
    public async Task<int> RunAsync(string job, Func<CancellationToken, Task<int>> work, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        IJobLockHandle? handle = null;
        try
        {
            handle = await _lock.TryAcquireAsync(job, LockTimeout, ct);
            if (handle is null)
            {
                _tracker.Record(new JobRunInfo(job, JobRunStatus.SkippedLockHeld, DateTime.UtcNow, 0, sw.Elapsed, null));
                _log.LogDebug("Job {Job} skipped: another instance holds the lock.", job);
                return 0;
            }

            var changed = await work(ct);
            _tracker.Record(new JobRunInfo(job, JobRunStatus.Succeeded, DateTime.UtcNow, changed, sw.Elapsed, null));
            return changed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogError("Job {Job} failed: {Type}", job, ex.GetType().Name);
            _tracker.Record(new JobRunInfo(job, JobRunStatus.Failed, DateTime.UtcNow, 0, sw.Elapsed, ex.GetType().Name));
            return 0;
        }
        finally
        {
            if (handle is not null) await handle.DisposeAsync();
        }
    }
}

public static class BackgroundJobServiceCollectionExtensions
{
    /// <summary>Idempotent registration of the lock, tracker and runner (safe to call from several modules).</summary>
    public static IServiceCollection AddBackgroundJobInfrastructure(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(BackgroundJobRunner))) return services;

        services.AddHealthChecks()
            .AddCheck<BakkahHolding.Web.HealthChecks.BackgroundJobsHealthCheck>("background-jobs",
                failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded, tags: new[] { "ready" });
        services.TryAddSingleton<IDistributedJobLock, SqlServerJobLock>();
        services.TryAddSingleton<IJobRunTracker, JobRunTracker>();
        services.TryAddSingleton<BackgroundJobRunner>();
        return services;
    }
}
