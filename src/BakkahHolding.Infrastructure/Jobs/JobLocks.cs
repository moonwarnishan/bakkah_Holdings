using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces.Jobs;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Jobs;

/// <summary>Process-local lock used by tests, the InMemory provider and as the fallback when SQL Server is not in use.</summary>
public sealed class InMemoryJobLock : IDistributedJobLock
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IJobLockHandle?> TryAcquireAsync(string name, TimeSpan timeout, CancellationToken ct = default)
    {
        var sem = _locks.GetOrAdd(name, _ => new SemaphoreSlim(1, 1));
        return await sem.WaitAsync(timeout, ct) ? new Handle(name, sem) : null;
    }

    private sealed class Handle : IJobLockHandle
    {
        private SemaphoreSlim? _sem;
        public Handle(string name, SemaphoreSlim sem) { Name = name; _sem = sem; }
        public string Name { get; }

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _sem, null)?.Release();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// SQL Server application lock (sp_getapplock, session-owned). A dedicated connection is held open for the
/// cycle; releasing the lock (or losing the connection) frees it, so a crashed instance never blocks the others.
/// Falls back to the in-memory lock when the context is not on SQL Server (InMemory/SQLite test providers).
/// </summary>
public sealed class SqlServerJobLock : IDistributedJobLock
{
    private readonly IServiceScopeFactory _scopes;
    private readonly InMemoryJobLock _fallback = new();
    private readonly ILogger<SqlServerJobLock> _log;
    private string? _connectionString;
    private bool _resolved;

    public SqlServerJobLock(IServiceScopeFactory scopes, ILogger<SqlServerJobLock> log)
    {
        _scopes = scopes;
        _log = log;
    }

    public async Task<IJobLockHandle?> TryAcquireAsync(string name, TimeSpan timeout, CancellationToken ct = default)
    {
        var cs = ResolveConnectionString();
        if (cs is null) return await _fallback.TryAcquireAsync(name, timeout, ct);

        var conn = new SqlConnection(cs);
        try
        {
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = @ms; SELECT @r;";
            cmd.Parameters.AddWithValue("@res", "bakkah:job:" + name);
            cmd.Parameters.AddWithValue("@ms", (int)Math.Clamp(timeout.TotalMilliseconds, 0, 60_000));
            cmd.CommandTimeout = (int)Math.Ceiling(timeout.TotalSeconds) + 15;
            var result = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            if (result >= 0) return new SqlHandle(name, conn, _log);

            await conn.DisposeAsync();
            return null;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    private string? ResolveConnectionString()
    {
        if (_resolved) return _connectionString;
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        _connectionString = db.Database.IsSqlServer() ? db.Database.GetConnectionString() : null;
        _resolved = true;
        return _connectionString;
    }

    private sealed class SqlHandle : IJobLockHandle
    {
        private SqlConnection? _conn;
        private readonly ILogger _log;
        public SqlHandle(string name, SqlConnection conn, ILogger log) { Name = name; _conn = conn; _log = log; }
        public string Name { get; }

        public async ValueTask DisposeAsync()
        {
            var conn = Interlocked.Exchange(ref _conn, null);
            if (conn is null) return;
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "EXEC sp_releaseapplock @Resource = @res, @LockOwner = 'Session';";
                cmd.Parameters.AddWithValue("@res", "bakkah:job:" + Name);
                await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                // Closing the session releases the lock anyway.
                _log.LogDebug("Job lock release fell back to connection close: {Type}", ex.GetType().Name);
            }
            finally
            {
                await conn.DisposeAsync();
            }
        }
    }
}

/// <summary>Thread-safe last-run store.</summary>
public sealed class JobRunTracker : IJobRunTracker
{
    private readonly ConcurrentDictionary<string, JobRunInfo> _last = new(StringComparer.OrdinalIgnoreCase);

    public void Record(JobRunInfo info) => _last[info.Name] = info;

    public IReadOnlyList<JobRunInfo> Snapshot() => _last.Values.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
}
