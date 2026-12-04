namespace BakkahHolding.Application.Interfaces.Jobs;

/// <summary>
/// Cross-instance mutual exclusion for background job cycles. Only the holder of a named lock may run that
/// job's cycle; other app instances skip the cycle. Dispose the handle to release.
/// </summary>
public interface IDistributedJobLock
{
    /// <summary>Tries to take the named lock, waiting at most <paramref name="timeout"/>. Returns null when another holder has it.</summary>
    Task<IJobLockHandle?> TryAcquireAsync(string name, TimeSpan timeout, CancellationToken ct = default);
}

/// <summary>A held lock. Disposing releases it (idempotent).</summary>
public interface IJobLockHandle : IAsyncDisposable
{
    string Name { get; }
}

public enum JobRunStatus
{
    Succeeded = 0,
    Failed = 1,
    SkippedLockHeld = 2
}

/// <summary>Outcome of the most recent cycle of one job on this instance.</summary>
public sealed record JobRunInfo(string Name, JobRunStatus Status, DateTime FinishedUtc, int ItemsChanged, TimeSpan Duration, string? ErrorType);

/// <summary>Remembers the last run per job (per instance) for diagnostics and the health endpoint.</summary>
public interface IJobRunTracker
{
    void Record(JobRunInfo info);
    IReadOnlyList<JobRunInfo> Snapshot();
}
