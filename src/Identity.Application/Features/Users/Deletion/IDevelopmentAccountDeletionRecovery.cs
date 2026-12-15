namespace Identity.Application.Features.Users.Deletion;

/// <summary>Runs a bounded batch of account deletion recovery work.</summary>
public interface IDevelopmentAccountDeletionRecovery
{
    /// <summary>Retries a page of requests while trusted recovery coordination is active.</summary>
    Task<DevelopmentAccountDeletionBatch> ProcessBatchAsync(Guid? afterOperationId, int limit,
        TimeSpan perRequestTimeout, CancellationToken cancellationToken);
}

/// <summary>Describes a bounded recovery batch without provider identifiers.</summary>
/// <param name="Attempted">The number of requests attempted.</param>
/// <param name="Failed">The number that must be retried.</param>
/// <param name="NextCursor">The next position, or null to restart from the beginning.</param>
public sealed record DevelopmentAccountDeletionBatch(int Attempted, int Failed, Guid? NextCursor);
