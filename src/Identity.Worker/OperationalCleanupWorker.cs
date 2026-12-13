using Identity.Application.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Periodically removes expired idempotency records and invitation delivery data.</summary>
/// <param name="scopeFactory">Creates scopes for cleanup-store operations.</param>
/// <param name="logger">The logger used to report cleanup activity and failures.</param>
internal sealed class OperationalCleanupWorker(IServiceScopeFactory scopeFactory,
    ILogger<OperationalCleanupWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Operational cleanup worker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromMinutes(1);
            var (Succeeded, Count) = await RunCleanupAsync("idempotency", store => store.DeleteExpiredIdempotencyAsync(1000, stoppingToken));
            if (Count > 0 && logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("Removed {Count} expired idempotency records.", Count);

            var invitations = await RunCleanupAsync("invitations", store => store.ExpireInvitationsAsync(1000, stoppingToken));
            if (invitations.Count > 0 && logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("Expired {Count} invitations.", invitations.Count);

            if (Succeeded && invitations.Succeeded && (Count == 1000 || invitations.Count > 0))
                delay = TimeSpan.Zero;

            await Task.Delay(delay, stoppingToken);
        }
    }

    private async Task<(bool Succeeded, int Count)> RunCleanupAsync(string name, Func<IOperationalCleanupStore, Task<int>> cleanup)
    {
        var count = 0;
        var succeeded = await ScopedDatabaseOperation.RunAsync(scopeFactory, logger, $"Operational cleanup {name}", async services =>
        {
            count = await cleanup(services.GetRequiredService<IOperationalCleanupStore>());
        });

        return (succeeded, count);
    }
}
