using Identity.Application.Authorization;

namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Provides transactionally consistent state and persistence for an ownership transfer.</summary>
public interface IOwnershipTransferTransaction : IAsyncDisposable
{
    /// <summary>Locks and returns the active actor and current grants, or null if inaccessible.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The locked actor or null.</returns>
    Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Reads the organization and actor membership after the actor lock is acquired.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="actorUserId">The locked actor's user identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The locked organization and actor membership state.</returns>
    Task<OwnershipTransferState> ReadStateAsync(Guid organizationId, Guid actorUserId, CancellationToken cancellationToken);

    /// <summary>Locks and reads an active target user and membership, or returns null if either is missing or the user is inactive.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="targetUserId">The proposed owner's user identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The target membership and version or null.</returns>
    Task<OwnershipTransferTarget?> ReadTargetAsync(Guid organizationId, Guid targetUserId, CancellationToken cancellationToken);

    /// <summary>Persists the transfer and audit atomically and returns the stored organization version.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="actorUserId">The locked actor's user identifier.</param>
    /// <param name="targetUserId">The proposed owner's user identifier.</param>
    /// <param name="expectedVersion">The expected organization version.</param>
    /// <param name="reason">The reason recorded in the audit.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The version stored after the transfer.</returns>
    Task<long> CompleteAsync(Guid organizationId, Guid actorUserId, Guid targetUserId, long expectedVersion,
        string reason, string correlationId, CancellationToken cancellationToken);
}
