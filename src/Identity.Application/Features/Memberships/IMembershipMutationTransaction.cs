using Identity.Application.Authorization;
using Identity.Application.Features.Memberships.Remove;
using Identity.Domain.Memberships;

namespace Identity.Application.Features.Memberships;

/// <summary>Provides transactionally consistent state and persistence for membership mutations.</summary>
public interface IMembershipMutationTransaction : IAsyncDisposable
{
    /// <summary>Locks and returns the active actor and current grants, or null if inaccessible.</summary>
    /// <param name="issuer">The actor's identity provider issuer.</param>
    /// <param name="subject">The actor's provider-issued subject.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The locked actor or null.</returns>
    Task<TenantActor?> FindActorAsync(string issuer, string subject, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Locks and reads the specified organization's membership, or returns null if inaccessible.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="membershipId">The membership identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The locked membership and version or null.</returns>
    Task<MembershipState?> ReadMembershipAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken);

    /// <summary>Locks and reads the owner's identity and target user's membership count.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="userId">The member's user identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The state needed to evaluate removal.</returns>
    Task<MembershipRemovalContext> ReadRemovalContextAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Locks and reads the currently persisted permissions for the requested role.</summary>
    /// <param name="roleCode">The requested role code.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The role's current permission codes.</returns>
    Task<IReadOnlyList<string>> ReadRolePermissionsAsync(string roleCode, CancellationToken cancellationToken);

    /// <summary>Removes the membership and commits its audit record atomically.</summary>
    /// <param name="membership">The locked membership to remove.</param>
    /// <param name="actorUserId">The locked actor's user identifier.</param>
    /// <param name="expectedVersion">The expected membership version.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the mutation.</returns>
    Task RemoveAsync(Membership membership, Guid actorUserId, long expectedVersion, string correlationId, CancellationToken cancellationToken);

    /// <summary>Changes the membership role and commits its audit record atomically.</summary>
    /// <param name="membership">The locked membership to update.</param>
    /// <param name="actorUserId">The locked actor's user identifier.</param>
    /// <param name="roleCode">The requested role code.</param>
    /// <param name="expectedVersion">The expected membership version.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the mutation.</returns>
    Task ChangeRoleAsync(Membership membership, Guid actorUserId, string roleCode, long expectedVersion, string correlationId, CancellationToken cancellationToken);
}
