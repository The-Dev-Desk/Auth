using Identity.Application.Features.Organizations.Sso;

namespace Identity.Api.Hosting;

/// <summary>Retries ticket revocation when its organization or issuing administrator loses access.</summary>
/// <param name="logger">The logger.</param>
/// <param name="scopes">The service scope factory.</param>
internal sealed class SsoTicketRecoveryWorker(IServiceScopeFactory scopes, ILogger<SsoTicketRecoveryWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError("SSO setup-ticket recovery scan failed ({ErrorType}).", exception.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    /// <summary>Deletes expired tickets and attempts a bounded batch of revocations.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal async Task ProcessAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredSsoTicket> candidates;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
            await store.DeleteExpiredTicketsAsync(100, cancellationToken);
            candidates = await store.FindRevocationCandidatesAsync(100, cancellationToken);
        }

        foreach (var candidate in candidates)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<ISsoSetupStore>();
                if (!await store.ClaimRevocationAttemptAsync(candidate.Id, cancellationToken))
                    continue;
                await scope.ServiceProvider.GetRequiredService<SsoTicketRevocationService>().RevokeAsync(candidate, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError("SSO setup-ticket revocation failed ({ErrorType}); recovery will retry.", exception.GetType().Name);
            }
        }
    }
}
