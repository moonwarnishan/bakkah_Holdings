namespace BakkahHolding.Web.Startup;

public enum DatabaseInitializationStatus
{
    Pending,
    Running,
    Succeeded,
    Failed
}

/// <summary>
/// Shared, thread-safe record of how the background database migration/seeding went.
/// Read by the /health endpoint so an uptime monitor can tell "site up but DB init failed"
/// apart from a healthy start.
/// </summary>
public sealed class DatabaseInitializationState
{
    private readonly object _lock = new();

    public DatabaseInitializationStatus Status { get; private set; } = DatabaseInitializationStatus.Pending;
    public int Attempts { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public string? LastError { get; private set; }

    public void MarkRunning(int attempt)
    {
        lock (_lock)
        {
            Status = DatabaseInitializationStatus.Running;
            Attempts = attempt;
        }
    }

    public void MarkSucceeded()
    {
        lock (_lock)
        {
            Status = DatabaseInitializationStatus.Succeeded;
            CompletedAtUtc = DateTimeOffset.UtcNow;
            LastError = null;
        }
    }

    public void MarkFailed(string error)
    {
        lock (_lock)
        {
            Status = DatabaseInitializationStatus.Failed;
            CompletedAtUtc = DateTimeOffset.UtcNow;
            LastError = error;
        }
    }
}
