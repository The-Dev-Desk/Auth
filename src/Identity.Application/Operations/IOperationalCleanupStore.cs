namespace Identity.Application.Operations;

/// <summary>Performs bounded cleanup of expired operational state.</summary>
public interface IOperationalCleanupStore
{
    /// <summary>Deletes expired idempotency records.</summary>
    /// <param name="maximumCount">The maximum number of records to delete.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The number of records deleted.</returns>
    Task<int> DeleteExpiredIdempotencyAsync(int maximumCount, CancellationToken cancellationToken);
    /// <summary>Expires pending invitations that have passed their expiration time.</summary>
    /// <param name="maximumCount">The maximum number of invitations to expire.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The number of invitations expired.</returns>
    Task<int> ExpireInvitationsAsync(int maximumCount, CancellationToken cancellationToken);
}
