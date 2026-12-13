using Identity.Application.Features.Invitations.Delivery;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Identity.Worker;

/// <summary>Configures the maximum delivery attempts for an invitation.</summary>
/// <param name="MaxAttempts">The maximum number of attempts before a delivery is dead-lettered.</param>
internal sealed record InvitationWorkerOptions(int MaxAttempts);

/// <summary>Claims and processes invitation email deliveries until the host is stopped.</summary>
/// <param name="scopeFactory">Creates scopes for delivery-store and processor dependencies.</param>
/// <param name="options">The invitation delivery settings.</param>
/// <param name="logger">The logger used to report delivery activity and failures.</param>
internal sealed class InvitationDeliveryWorker(IServiceScopeFactory scopeFactory, InvitationWorkerOptions options,
    ILogger<InvitationDeliveryWorker> logger) : BackgroundService
{
    private readonly string workerId = Guid.NewGuid().ToString("N");

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Invitation delivery worker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IInvitationDeliveryStore>();
                var expired = await store.DeleteExpiredSecretsAsync(100, stoppingToken);
                if (expired > 0 && logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Removed {Count} expired invitation delivery secrets.", expired);

                var leases = await store.ClaimAsync(workerId, 1, options.MaxAttempts, TimeSpan.FromMinutes(2), stoppingToken);
                if (leases.Count == 0) wait = true;
                else
                {
                    var processor = scope.ServiceProvider.GetRequiredService<InvitationDeliveryProcessor>();
                    var outcome = await processor.ProcessAsync(leases[0], stoppingToken);
                    if (outcome is InvitationDeliveryOutcome.DeadLettered or InvitationDeliveryOutcome.LeaseLostAfterSend)
                        logger.LogWarning("Invitation delivery ended with outcome {Outcome}.", outcome);
                    else if (logger.IsEnabled(LogLevel.Information))
                        logger.LogInformation("Invitation delivery ended with outcome {Outcome}.", outcome);
                }
            }
            catch (SqlException exception)
            {
                logger.LogError("Invitation delivery database operation failed with SQL error {ErrorNumber}.", exception.Number);
                wait = true;
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException databaseError)
            {
                logger.LogError("Invitation delivery database operation failed with SQL error {ErrorNumber}.", databaseError.Number);
                wait = true;
            }
            catch (TimeoutException)
            {
                logger.LogError("Invitation delivery database operation timed out.");
                wait = true;
            }

            if (wait) await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
