using Microsoft.Extensions.Diagnostics.HealthChecks;
using BakkahHolding.Web.Startup;

namespace BakkahHolding.Web.HealthChecks;

/// <summary>Reports the outcome of the background migration/seeding run.</summary>
public sealed class DatabaseInitializationHealthCheck : IHealthCheck
{
    private readonly DatabaseInitializationState _state;

    public DatabaseInitializationHealthCheck(DatabaseInitializationState state)
    {
        _state = state;
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>
        {
            ["status"] = _state.Status.ToString(),
            ["attempts"] = _state.Attempts,
            ["completedAtUtc"] = _state.CompletedAtUtc?.ToString("O") ?? string.Empty
        };

        var result = _state.Status switch
        {
            DatabaseInitializationStatus.Succeeded => HealthCheckResult.Healthy("Migrations and seeding completed.", data),
            DatabaseInitializationStatus.Failed => HealthCheckResult.Degraded("Database initialization failed: " + _state.LastError, data: data),
            _ => HealthCheckResult.Degraded("Database initialization still in progress.", data: data)
        };

        return Task.FromResult(result);
    }
}
