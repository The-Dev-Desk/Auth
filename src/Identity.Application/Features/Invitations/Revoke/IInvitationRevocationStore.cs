namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Starts transactions for invitation revocation.</summary>
public interface IInvitationRevocationStore
{
    /// <summary>Begins a transaction for a revocation request.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction owned by the caller.</returns>
    Task<IInvitationRevocationTransaction> BeginAsync(CancellationToken cancellationToken);
}
