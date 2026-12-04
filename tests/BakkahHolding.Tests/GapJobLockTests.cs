using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces.Jobs;
using BakkahHolding.Infrastructure.Jobs;
using BakkahHolding.Web.HealthChecks;
using BakkahHolding.Web.Services.Jobs;

namespace BakkahHolding.Tests;

/// <summary>G14: background jobs are single-instance safe, exception-safe and observable.</summary>
public class GapJobLockTests
{
    private static (BackgroundJobRunner Runner, InMemoryJobLock Lock, JobRunTracker Tracker) Create()
    {
        var jobLock = new InMemoryJobLock();
        var tracker = new JobRunTracker();
        return (new BackgroundJobRunner(jobLock, tracker, NullLogger<BackgroundJobRunner>.Instance), jobLock, tracker);
    }

    [Fact]
    public async Task Lock_IsExclusive_AndReleasedOnDispose()
    {
        var jobLock = new InMemoryJobLock();
        var first = await jobLock.TryAcquireAsync("job-a", TimeSpan.Zero);
        Assert.NotNull(first);

        Assert.Null(await jobLock.TryAcquireAsync("job-a", TimeSpan.Zero));
        var other = await jobLock.TryAcquireAsync("job-b", TimeSpan.Zero);
        Assert.NotNull(other);

        await first!.DisposeAsync();
        await first.DisposeAsync(); // idempotent
        var again = await jobLock.TryAcquireAsync("job-a", TimeSpan.Zero);
        Assert.NotNull(again);
        await again!.DisposeAsync();
        await other!.DisposeAsync();
    }

    [Fact]
    public async Task Runner_SkipsCycle_WhenAnotherInstanceHoldsLock()
    {
        var (runner, jobLock, tracker) = Create();
        await using var held = await jobLock.TryAcquireAsync("rent", TimeSpan.Zero);
        var ran = false;

        var changed = await runner.RunAsync("rent", _ => { ran = true; return Task.FromResult(5); }, CancellationToken.None);

        Assert.False(ran);
        Assert.Equal(0, changed);
        Assert.Equal(JobRunStatus.SkippedLockHeld, tracker.Snapshot().Single(r => r.Name == "rent").Status);
    }

    [Fact]
    public async Task Runner_ReleasesLock_AndRecordsFailure_WhenJobThrows()
    {
        var (runner, jobLock, tracker) = Create();

        var changed = await runner.RunAsync("payments", _ => throw new InvalidOperationException("boom"), CancellationToken.None);

        Assert.Equal(0, changed);
        var info = tracker.Snapshot().Single();
        Assert.Equal(JobRunStatus.Failed, info.Status);
        Assert.Equal(nameof(InvalidOperationException), info.ErrorType);

        // Lock must be free again so the next cycle can run.
        var next = await runner.RunAsync("payments", _ => Task.FromResult(2), CancellationToken.None);
        Assert.Equal(2, next);
        Assert.Equal(JobRunStatus.Succeeded, tracker.Snapshot().Single().Status);
        var probe = await jobLock.TryAcquireAsync("payments", TimeSpan.Zero);
        Assert.NotNull(probe);
        await probe!.DisposeAsync();
    }

    [Fact]
    public async Task Runner_PropagatesCancellation()
    {
        var (runner, _, _) = Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.RunAsync("x", _ => Task.FromResult(0), cts.Token));
    }

    [Fact]
    public async Task ConcurrentCycles_OnlyOneRuns()
    {
        var (runner, _, _) = Create();
        var running = 0;
        var maxSeen = 0;
        var gate = new TaskCompletionSource();

        async Task<int> Work(CancellationToken _)
        {
            var now = Interlocked.Increment(ref running);
            maxSeen = Math.Max(maxSeen, now);
            await gate.Task;
            Interlocked.Decrement(ref running);
            return 1;
        }

        var a = runner.RunAsync("same", Work, CancellationToken.None);
        await Task.Delay(100);
        var b = runner.RunAsync("same", Work, CancellationToken.None);
        var second = await b; // skipped after the 1s lock timeout
        gate.SetResult();
        var first = await a;

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Equal(1, maxSeen);
    }

    [Fact]
    public async Task HealthCheck_ReportsLastRunPerJob_AndDegradesOnFailure()
    {
        var (runner, _, tracker) = Create();
        var check = new BackgroundJobsHealthCheck(tracker);

        var empty = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, empty.Status);

        await runner.RunAsync("rent", _ => Task.FromResult(1), CancellationToken.None);
        var ok = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, ok.Status);
        Assert.True(ok.Data.ContainsKey("rent"));

        await runner.RunAsync("payments", _ => throw new InvalidOperationException(), CancellationToken.None);
        var bad = await check.CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Degraded, bad.Status);
        Assert.True(bad.Data.ContainsKey("payments"));
    }
}
