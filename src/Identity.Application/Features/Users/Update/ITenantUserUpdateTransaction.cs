using Identity.Application.Authorization;

namespace Identity.Application.Features.Users.Update;

/// <summary>Provides locked state and persistence for a tenant user update.</summary>
public interface ITenantUserUpdateTransaction : IAsyncDisposable
{
    /// <summary>Locks and returns the active actor and current grants, or null if inaccessible.</summary>
    /// <param name="issuer">The identity issuer.</param>
    /// <param name="subject">The identity subject.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The actor, or null if inaccessible.</returns>
    Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Locks and reads an active tenant user, or returns null if inaccessible.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="userId">The target user identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The user state, or null if inaccessible.</returns>
    Task<TenantUserUpdateState?> ReadAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Persists the display name and audit atomically.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="userId">The target user identifier.</param>
    /// <param name="actorUserId">The acting user identifier.</param>
    /// <param name="displayName">The new display name.</param>
    /// <param name="expectedVersion">The expected user version.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the operation.</returns>
    Task CompleteAsync(Guid organizationId, Guid userId, Guid actorUserId, string displayName, long expectedVersion,
        string correlationId, CancellationToken cancellationToken);
}
