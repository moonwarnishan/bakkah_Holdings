using Microsoft.Extensions.Diagnostics.HealthChecks;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.HealthChecks;

/// <summary>Lightweight "can we open a connection" check against the application database.</summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly ApplicationDbContext _context;

    public DatabaseHealthCheck(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));

            var canConnect = await _context.Database.CanConnectAsync(timeout.Token);
            return canConnect
                ? HealthCheckResult.Healthy("Database reachable.")
                : HealthCheckResult.Unhealthy("Database connection could not be opened.");
        }
        catch (Exception ex)
        {
            // Exception type only - never the connection string or server details.
            return HealthCheckResult.Unhealthy("Database check failed: " + ex.GetType().Name, ex);
        }
    }
}
