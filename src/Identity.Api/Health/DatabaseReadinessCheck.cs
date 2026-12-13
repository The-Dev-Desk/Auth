using Identity.Infrastructure.Persistence.Database;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Identity.Api.Health;

/// <summary>Reports database connectivity as an application readiness check.</summary>
/// <param name="scopeFactory">Creates the scope used to resolve the database connectivity service.</param>
internal sealed class DatabaseReadinessCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IDatabaseConnectivity>();

        try
        {
            return await db.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (TimeoutException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
