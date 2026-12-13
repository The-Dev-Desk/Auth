namespace Identity.Application.Features.Memberships;

/// <summary>Starts transactions for membership mutations.</summary>
public interface IMembershipMutationStore
{
    /// <summary>Begins a membership mutation transaction.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for consistent reads and the eventual mutation.</returns>
    Task<IMembershipMutationTransaction> BeginAsync(CancellationToken cancellationToken);
}
