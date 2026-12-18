namespace Identity.Application.Features.Users.Deletion;

/// <summary>Runs a bounded batch of account deletion recovery work.</summary>
public interface IDevelopmentAccountDeletionRecovery
{
    /// <summary>Retries a page of requests while trusted recovery coordination is active.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="afterOperationId">The last operation identifier from the previous page, if any.</param>
    /// <param name="limit">The maximum number of items.</param>
    /// <param name="perRequestTimeout">The timeout for each deletion request.</param>
    /// <returns>The result of the recovery batch.</returns>
    Task<DevelopmentAccountDeletionBatch> ProcessBatchAsync(Guid? afterOperationId, int limit,
        TimeSpan perRequestTimeout, CancellationToken cancellationToken);
}

/// <summary>Describes a bounded recovery batch without provider identifiers.</summary>
/// <param name="Attempted">The number of requests attempted.</param>
/// <param name="Failed">The number that must be retried.</param>
/// <param name="NextCursor">The next position, or null to restart from the beginning.</param>
public sealed record DevelopmentAccountDeletionBatch(int Attempted, int Failed, Guid? NextCursor);
