using Identity.Application.Identity;

namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Starts transactions for invitation acceptance.</summary>
public interface IInvitationAcceptanceStore
{
    /// <summary>Begins a transaction for a verified identity and invitation.</summary>
    /// <param name="profile">The verified provider identity profile.</param>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The transaction used for locked reads and persistence.</returns>
    Task<IInvitationAcceptanceTransaction> BeginAsync(IdentityProfile profile, Guid invitationId,
        string correlationId, CancellationToken cancellationToken);
}
