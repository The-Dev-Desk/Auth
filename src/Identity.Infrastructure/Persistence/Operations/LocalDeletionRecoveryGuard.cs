namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Checks that a development database does not expose data restored from before a deletion.</summary>
/// <param name="journal">The local journal stored outside the database backup.</param>
internal sealed class LocalDeletionRecoveryGuard(LocalDeletionJournal journal)
{
    /// <summary>Rejects unresolved intents and completed deletions not yet reflected in the database.</summary>
    /// <param name="isApplied">Checks whether a committed operation is reflected in the database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task completed after all operations have been verified.</returns>
    public async Task EnsureSafeAsync(Func<LocalDeletionOperation, CancellationToken, Task<bool>> isApplied, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isApplied);
        foreach (var operation in journal.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (operation.Phase == "pending")
                throw new InvalidOperationException("The deletion journal has an unresolved operation; reconcile it before exposing the database.");
            if (operation.Phase == "committed" && !await isApplied(operation, cancellationToken))
                throw new InvalidOperationException("The restored database does not reflect a committed deletion; reconcile it before exposing the database.");
        }
    }
}
