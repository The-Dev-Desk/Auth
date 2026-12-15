using Identity.Application.Authorization;
using Identity.Application.Features.Invitations.Create;

namespace Identity.Application.Features.Invitations.Resend;

/// <summary>Provides locked authorization, replay, and persistence for invitation resend.</summary>
public interface IInvitationResendTransaction : IAsyncDisposable
{
    /// <summary>Locks and resolves the acting tenant member.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The actor, or null when inaccessible.</returns>
    Task<TenantActor?> FindActorAsync(CancellationToken cancellationToken);

    /// <summary>Checks an existing idempotency record.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The replay or conflict, or null for a new request.</returns>
    Task<InvitationResendResult?> FindExistingAsync(CancellationToken cancellationToken);

    /// <summary>Checks the locked invitation state, grants, version, expiry, and resend quota.</summary>
    /// <param name="actor">The authorized actor and current permissions.</param>
    /// <param name="now">The time used to evaluate expiry and quota.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A rejection, or null if resending is allowed.</returns>
    Task<InvitationResendResult?> CheckAsync(TenantActor actor, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Rotates the credential and atomically queues delivery, audit, and replay data.</summary>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="material">The protected replacement credential.</param>
    /// <param name="now">The transaction timestamp.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The queued invitation metadata.</returns>
    Task<InvitationResendResult> CompleteAsync(Guid actorUserId, PreparedInvitation material, DateTimeOffset now, CancellationToken cancellationToken);
}
