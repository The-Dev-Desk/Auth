using Identity.Domain;
using Identity.Domain.Memberships;

namespace Identity.Application.Features.Memberships.Remove;

/// <summary>Coordinates membership removal.</summary>
/// <param name="store">The store that starts membership mutation transactions.</param>
public sealed class RemoveMembershipService(IMembershipMutationStore store)
{
    /// <summary>Requests removal of a membership.</summary>
    /// <param name="input">The membership removal request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The removal outcome.</returns>
    public Task<MembershipRemovalStatus> RemoveAsync(RemoveMembershipInput input, CancellationToken cancellationToken = default) =>
        ExecuteAsync(input, false, cancellationToken);

    /// <summary>Requests removal of the caller's own membership.</summary>
    /// <param name="input">The membership removal request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The removal outcome.</returns>
    public Task<MembershipRemovalStatus> LeaveAsync(RemoveMembershipInput input, CancellationToken cancellationToken = default) =>
        ExecuteAsync(input, true, cancellationToken);

    private Task<MembershipRemovalStatus> ExecuteAsync(RemoveMembershipInput input, bool selfOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (issuer, subject, organizationId, membershipId, expectedVersion, correlationId) = input;
        MembershipMutationValidation.ValidateIdentityAndTarget(issuer, subject, organizationId, membershipId);
        MembershipMutationValidation.ValidateVersionAndCorrelation(expectedVersion, correlationId);

        return RemoveValidatedAsync(input, selfOnly, cancellationToken);
    }

    private async Task<MembershipRemovalStatus> RemoveValidatedAsync(RemoveMembershipInput input, bool selfOnly, CancellationToken cancellationToken)
    {
        var (issuer, subject, organizationId, membershipId, expectedVersion, correlationId) = input;
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);

        if (actor is null)
            return MembershipRemovalStatus.Inaccessible;

        if (!actor.Permissions.Contains(PermissionCodes.Tenant.UserDelete, StringComparer.Ordinal))
            return MembershipRemovalStatus.Forbidden;

        var state = await transaction.ReadMembershipAsync(organizationId, membershipId, cancellationToken);

        if (state is null)
            return MembershipRemovalStatus.Inaccessible;

        if (selfOnly && state.Membership.UserId != actor.UserId)
            return MembershipRemovalStatus.Inaccessible;

        if (state.Version != expectedVersion)
            return MembershipRemovalStatus.PreconditionFailed;

        var ownerUserId = await transaction.ReadOrganizationOwnerAsync(organizationId, cancellationToken);

        switch (state.Membership.EvaluateRemoval(ownerUserId))
        {
            case MembershipRemovalDecision.OwnerRemovalProhibited:
                return MembershipRemovalStatus.OwnerRemovalProhibited;
            case MembershipRemovalDecision.Allowed:
                break;
            default:
                throw new InvalidOperationException("Unknown membership removal decision.");
        }

        if (state.Membership.UserId == actor.UserId && state.Membership.RoleCode != RoleCodes.Admin)
            return MembershipRemovalStatus.Forbidden;

        await transaction.RemoveAsync(state.Membership, actor.UserId, expectedVersion, correlationId, cancellationToken);
        return MembershipRemovalStatus.Removed;
    }
}
