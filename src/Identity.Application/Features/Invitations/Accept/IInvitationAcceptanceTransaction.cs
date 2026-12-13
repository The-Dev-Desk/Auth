namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Provides locked state and persistence for invitation acceptance.</summary>
public interface IInvitationAcceptanceTransaction : IAsyncDisposable
{
    /// <summary>Locks and reads the invitation and its organization.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The invitation state, or null if unavailable.</returns>
    Task<InvitationAcceptanceState?> ReadInvitationAsync(CancellationToken cancellationToken);

    /// <summary>Locks and verifies the provider identity and its user, if present.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The identity verification state.</returns>
    Task<InvitationAcceptanceIdentity> ReadIdentityAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Checks membership in the locked organization.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="userId">The user identifier.</param>
    /// <param name="activeOnly">Whether to check only active memberships.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Whether a matching membership exists.</returns>
    Task<bool> HasMembershipAsync(Guid organizationId, Guid userId, bool activeOnly, CancellationToken cancellationToken);

    /// <summary>Creates membership and any new identity, then accepts and audits the invitation atomically.</summary>
    /// <param name="invitation">The locked invitation state.</param>
    /// <param name="userId">The existing user identifier, if any.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The acceptance result.</returns>
    Task<InvitationAcceptanceResult> CompleteAsync(InvitationAcceptanceState invitation, Guid? userId, CancellationToken cancellationToken);
}
