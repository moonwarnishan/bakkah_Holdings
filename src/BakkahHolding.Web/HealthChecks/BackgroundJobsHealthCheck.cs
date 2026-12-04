using Microsoft.Extensions.Diagnostics.HealthChecks;
using BakkahHolding.Application.Interfaces.Jobs;

namespace BakkahHolding.Web.HealthChecks;

/// <summary>Reports the last run of every background job on this instance. Degraded when a job's last run failed.</summary>
public sealed class BackgroundJobsHealthCheck : IHealthCheck
{
    private readonly IJobRunTracker _tracker;

    public BackgroundJobsHealthCheck(IJobRunTracker tracker) => _tracker = tracker;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var runs = _tracker.Snapshot();
        var data = new Dictionary<string, object>();
        foreach (var r in runs)
            data[r.Name] = $"{r.Status} at {r.FinishedUtc:u}, changed={r.ItemsChanged}, {r.Duration.TotalMilliseconds:0} ms" + (r.ErrorType is null ? "" : ", error=" + r.ErrorType);

        var failed = runs.Where(r => r.Status == JobRunStatus.Failed).Select(r => r.Name).ToList();
        if (failed.Count > 0)
            return Task.FromResult(HealthCheckResult.Degraded("Last run failed: " + string.Join(", ", failed), data: data));

        return Task.FromResult(HealthCheckResult.Healthy(runs.Count == 0 ? "No job has run yet." : "Background jobs OK.", data));
    }
}
