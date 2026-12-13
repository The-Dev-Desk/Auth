using Identity.Application.Operations;
using Identity.Application.ProviderLogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Configures operational queue, audit-storage, and provider-checkpoint monitoring.</summary>
/// <param name="Interval">The delay between monitoring cycles.</param>
/// <param name="OldestDueWarning">The oldest-due threshold that triggers a queue warning.</param>
/// <param name="MonitorProviderCheckpoints">Whether provider checkpoints should be monitored.</param>
/// <param name="ProviderCheckpointAgeWarning">The checkpoint age that triggers a warning.</param>
internal sealed record OperationalMonitorOptions(TimeSpan Interval, TimeSpan OldestDueWarning,
    bool MonitorProviderCheckpoints, TimeSpan ProviderCheckpointAgeWarning);

/// <summary>Periodically reports operational queue, audit-storage, and provider-checkpoint health.</summary>
/// <param name="scopeFactory">Creates scopes for operational health queries.</param>
/// <param name="options">The monitoring interval and warning thresholds.</param>
/// <param name="logger">The logger used to report operational health.</param>
internal sealed class OperationalMonitorWorker(IServiceScopeFactory scopeFactory, OperationalMonitorOptions options,
    ILogger<OperationalMonitorWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Operational monitoring worker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            await ScopedDatabaseOperation.RunAsync(scopeFactory, logger, "Operational monitoring check queues", async services =>
            {
                var queues = await services.GetRequiredService<IOperationalMonitor>().ReadAsync(stoppingToken);
                foreach (var queue in queues)
                {
                    if (queue.RequiresAttention(options.OldestDueWarning))
                        logger.LogWarning("Queue {Queue} has {Due} due, {DeadLettered} dead-lettered, oldest due {OldestDueSeconds} seconds.",
                            queue.Queue, queue.Due, queue.DeadLettered, queue.OldestDueSeconds);
                    else if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Queue {Queue} has {Due} due, {DeadLettered} dead-lettered, oldest due {OldestDueSeconds} seconds.",
                            queue.Queue, queue.Due, queue.DeadLettered, queue.OldestDueSeconds);
                }
            });
            await ScopedDatabaseOperation.RunAsync(scopeFactory, logger, "Operational monitoring check audit storage", async services =>
            {
                var audit = await services.GetRequiredService<IAuditHealthMonitor>().ReadAsync(stoppingToken);
                if (audit.RequiresAttention)
                    logger.LogError("Audit storage health check failed: append-only trigger active {TriggerActive}, function intact {FunctionIntact}, total bytes {TotalBytes}.",
                        audit.AppendOnlyTriggerActive, audit.AppendOnlyFunctionIntact, audit.TotalBytes);
                else if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Audit storage health: append-only trigger active {TriggerActive}, function intact {FunctionIntact}, total bytes {TotalBytes}.",
                        audit.AppendOnlyTriggerActive, audit.AppendOnlyFunctionIntact, audit.TotalBytes);
            });
            if (options.MonitorProviderCheckpoints)
            {
                await ScopedDatabaseOperation.RunAsync(scopeFactory, logger, "Operational monitoring check provider checkpoints", async services =>
                {
                    var health = await services.GetRequiredService<IProviderCheckpointMonitor>().ReadAsync(stoppingToken);
                    if (health.RequiresAttention(options.ProviderCheckpointAgeWarning))
                        logger.LogWarning("Provider checkpoints: {CheckpointCount} total, {FutureCount} in the future, oldest age {OldestAgeSeconds} seconds.",
                            health.Count, health.FutureCount, health.OldestAgeSeconds);
                    else if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Provider checkpoints: {CheckpointCount} total, {FutureCount} in the future, oldest age {OldestAgeSeconds} seconds.",
                            health.Count, health.FutureCount, health.OldestAgeSeconds);
                });
            }
            await Task.Delay(options.Interval, stoppingToken);
        }
    }

}
