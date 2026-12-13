using Identity.Application.ProviderLogs;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Configures provider-log polling and event/checkpoint age warnings.</summary>
/// <param name="PollInterval">The normal delay between provider-log polls.</param>
/// <param name="EventAgeWarning">The age at which retrieved events are reported as delayed.</param>
/// <param name="CheckpointAgeWarning">The age at which a persisted checkpoint is reported as stale.</param>
internal sealed record ProviderLogWorkerOptions(TimeSpan PollInterval, TimeSpan EventAgeWarning, TimeSpan CheckpointAgeWarning);

/// <summary>Polls provider logs, commits checkpointed pages, and reports ingestion health.</summary>
/// <param name="scopeFactory">Creates scopes for provider-log persistence operations.</param>
/// <param name="source">The provider-log source to poll.</param>
/// <param name="options">Polling and age-warning settings.</param>
/// <param name="timeProvider">Provides the current time for event-age calculations.</param>
/// <param name="logger">The logger used to report worker activity and failures.</param>
internal sealed class ProviderLogWorker(IServiceScopeFactory scopeFactory, IProviderLogSource source, ProviderLogWorkerOptions options,
    TimeProvider timeProvider, ILogger<ProviderLogWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Provider log worker started.");
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = options.PollInterval;
            var failed = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IProviderLogStore>();
                var checkpoint = await store.GetOrCreateAsync(source.Issuer, source.InitialUrl, stoppingToken);
                var now = timeProvider.GetUtcNow();
                var checkpointAge = (now - checkpoint.UpdatedAt).TotalSeconds;
                switch (ProviderLogCheckpointHealth.Evaluate(checkpoint.UpdatedAt, now, options.CheckpointAgeWarning))
                {
                    case ProviderLogCheckpointState.Stale:
                        logger.LogWarning("Provider log checkpoint has not been committed for {CheckpointAgeSeconds} seconds.", checkpointAge);
                        break;
                    case ProviderLogCheckpointState.Future:
                        logger.LogWarning("Provider log checkpoint timestamp is {CheckpointAgeSeconds} seconds ahead of the worker clock.", -checkpointAge);
                        break;
                }

                var page = await source.ReadAsync(checkpoint.NextUrl, stoppingToken);
                if (await store.CommitAsync(source.Issuer, checkpoint, page, stoppingToken))
                {
                    if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Provider log page committed with {Count} records.", page.Events.Count);

                    if (page.Events.Count > 0)
                    {
                        var oldestAge = Math.Max(0, (timeProvider.GetUtcNow() - page.Events.Min(x => x.OccurredAt)).TotalSeconds);
                        if (oldestAge >= options.EventAgeWarning.TotalSeconds)
                            logger.LogWarning("Oldest event in the provider log page is {EventAgeSeconds} seconds old.", oldestAge);
                        else if (logger.IsEnabled(LogLevel.Information))
                            logger.LogInformation("Oldest event in the provider log page is {EventAgeSeconds} seconds old.", oldestAge);
                    }

                    if (page.Events.Count == 100) delay = TimeSpan.Zero;
                }
                else
                    logger.LogWarning("Provider log checkpoint changed during retrieval; the page will be retried.");
            }
            catch (ProviderLogUnavailableException exception)
            {
                failed = true;
                logger.LogError("Provider log retrieval failed: {Reason}", exception.Message);
            }
            catch (ProviderLogCheckpointException)
            {
                failed = true;
                logger.LogError("The persisted provider log checkpoint is invalid and requires operator investigation; polling will retry without advancing it.");
            }
            catch (SqlException exception)
            {
                failed = true;
                logger.LogError("Provider log database operation failed with SQL error {ErrorNumber}.", exception.Number);
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException databaseError)
            {
                failed = true;
                logger.LogError("Provider log database operation failed with SQL error {ErrorNumber}.", databaseError.Number);
            }
            catch (TimeoutException)
            {
                failed = true;
                logger.LogError("Provider log database operation timed out.");
            }

            if (failed)
            {
                failures = Math.Min(failures + 1, 100);
                delay = ProviderLogBackoff.Delay(options.PollInterval, failures, Random.Shared.NextDouble());
            }
            else failures = 0;

            if (delay > TimeSpan.Zero) await Task.Delay(delay, stoppingToken);
        }
    }
}
