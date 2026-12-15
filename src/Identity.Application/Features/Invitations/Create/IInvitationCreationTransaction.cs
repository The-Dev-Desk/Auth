using Identity.Application.Authorization;

namespace Identity.Application.Features.Invitations.Create;

/// <summary>Provides locked state and persistence for invitation creation.</summary>
public interface IInvitationCreationTransaction : IAsyncDisposable
{
    /// <summary>Locks and returns the active actor and grants, or null if inaccessible.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The actor, or null if inaccessible.</returns>
    Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken);

    /// <summary>Locks and reads the requested role's current grants.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The role's permission codes.</returns>
    Task<IReadOnlyList<string>> ReadRolePermissionsAsync(CancellationToken cancellationToken);

    /// <summary>Returns an existing replay or idempotency conflict, or null if no result exists.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The existing result, or null if none exists.</returns>
    Task<InvitationCreationResult?> FindExistingAsync(CancellationToken cancellationToken);

    /// <summary>Checks whether the recipient already has an active membership in this organization.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Whether an active member has the recipient's normalized email.</returns>
    Task<bool> IsActiveMemberAsync(CancellationToken cancellationToken);

    /// <summary>Expires stale invitations and reports whether a pending invitation remains.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Whether a pending invitation remains.</returns>
    Task<bool> ExpireAndCheckPendingAsync(CancellationToken cancellationToken);

    /// <summary>Creates the invitation, delivery secret, idempotency result and audit atomically.</summary>
    /// <param name="actorUserId">The acting user identifier.</param>
    /// <param name="material">The prepared invitation material.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The creation result.</returns>
    Task<InvitationCreationResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, CancellationToken cancellationToken);
}
