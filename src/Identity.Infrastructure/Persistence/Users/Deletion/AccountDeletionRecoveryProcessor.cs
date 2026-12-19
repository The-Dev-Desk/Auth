using System.Data.Common;
using Azure;
using Identity.Application.Identity;

namespace Identity.Infrastructure.Persistence.Users.Deletion;

/// <summary>Processes a bounded page of account deletion requests without scheduling or exposing a host.</summary>
/// <param name="coordinator">The journal-backed account coordinator.</param>
internal sealed class AccountDeletionRecoveryProcessor(AccountDeletionCoordinator coordinator)
{
    /// <summary>Attempts at most <paramref name="limit"/> requests with a separate timeout for each request.</summary>
    /// <remarks>Only a trusted, non-exposing recovery host may invoke this processor.</remarks>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="afterOperationId">The last operation identifier from the previous page, if any.</param>
    /// <param name="limit">The maximum number of items.</param>
    /// <param name="perRequestTimeout">The timeout for each deletion request.</param>
    /// <returns>The result of the recovery batch.</returns>
    public async Task<AccountDeletionRecoveryBatch> ProcessBatchAsync(
        Guid? afterOperationId, int limit, TimeSpan perRequestTimeout, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (perRequestTimeout < TimeSpan.FromSeconds(1) || perRequestTimeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(perRequestTimeout));
        var requests = await coordinator.ListPendingAsync(afterOperationId, limit, cancellationToken);
        var failed = 0;
        foreach (var (operationId, userId) in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(perRequestTimeout);
            try
            {
                await coordinator.RetryAsync(operationId, userId, "account-deletion-retry", timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                failed++;
            }
            catch (IdentityProviderUnavailableException)
            {
                failed++;
            }
            catch (InvalidOperationException)
            {
                failed++;
            }
            catch (DbException)
            {
                failed++;
            }
            catch (RequestFailedException)
            {
                failed++;
            }
            catch (IOException)
            {
                failed++;
            }
        }
        var cursor = requests.Count == limit ? requests[^1].OperationId : (Guid?)null;
        return new AccountDeletionRecoveryBatch(requests.Count, failed, cursor);
    }
}

/// <summary>Summarizes a recovery batch without provider identifiers.</summary>
/// <param name="Attempted">The number of requests attempted.</param>
/// <param name="Failed">The number of requests requiring another attempt.</param>
/// <param name="NextCursor">The next position, or null to restart from the beginning.</param>
internal sealed record AccountDeletionRecoveryBatch(int Attempted, int Failed, Guid? NextCursor);
