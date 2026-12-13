using Identity.Application.Authorization;

namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Provides transactionally consistent state and persistence for invitation revocation.</summary>
public interface IInvitationRevocationTransaction : IAsyncDisposable
{
    /// <summary>Locks and returns the active actor and current grants, or null if inaccessible.</summary>
    /// <param name="issuer">The identity issuer.</param>
    /// <param name="subject">The identity subject.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The actor, or null if inaccessible.</returns>
    Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Locks and reads an invitation in the specified organization, or returns null if inaccessible.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The invitation state, or null if inaccessible.</returns>
    Task<InvitationRevocationState?> ReadAsync(Guid organizationId, Guid invitationId, CancellationToken cancellationToken);

    /// <summary>Revokes the locked invitation and commits its secret deletion and audit atomically.</summary>
    /// <param name="state">The locked invitation state.</param>
    /// <param name="actorUserId">The acting user identifier.</param>
    /// <param name="revokedAt">The revocation time.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the operation.</returns>
    Task CompleteAsync(InvitationRevocationState state, Guid actorUserId, DateTimeOffset revokedAt,
        string correlationId, CancellationToken cancellationToken);
}
