using Identity.Domain;
using Identity.Domain.Memberships;

namespace Identity.Application.Features.Memberships.ChangeRole;

/// <summary>Coordinates membership role changes.</summary>
/// <param name="store">The store that starts membership mutation transactions.</param>
public sealed class ChangeMembershipRoleService(IMembershipMutationStore store)
{
    /// <summary>Requests a membership role change.</summary>
    /// <param name="input">The membership role change request.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The role change result.</returns>
    public Task<MembershipRoleChangeResult> ChangeAsync(ChangeMembershipRoleInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var (issuer, subject, organizationId, membershipId, roleCode, expectedVersion, correlationId) = input;
        MembershipMutationValidation.ValidateIdentityAndTarget(issuer, subject, organizationId, membershipId);
        ValidateRole(roleCode);
        MembershipMutationValidation.ValidateVersionAndCorrelation(expectedVersion, correlationId);

        return ChangeValidatedAsync(input, cancellationToken);
    }

    private static void ValidateRole(string roleCode)
    {
        if (string.IsNullOrWhiteSpace(roleCode) || !DefaultRolePermissions.Catalog.ContainsKey(roleCode))
        {
            throw new ArgumentException("The role is not part of the fixed role catalog.", nameof(roleCode));
        }
    }

    private async Task<MembershipRoleChangeResult> ChangeValidatedAsync(ChangeMembershipRoleInput input, CancellationToken cancellationToken)
    {
        var (issuer, subject, organizationId, membershipId, roleCode, expectedVersion, correlationId) = input;
        await using var transaction = await store.BeginAsync(cancellationToken);
        var actor = await transaction.FindActorAsync(issuer, subject, organizationId, cancellationToken);

        if (actor is null)
            return new(MembershipRoleChangeStatus.Inaccessible);

        if (!actor.Permissions.Contains(PermissionCodes.Tenant.MembershipWrite, StringComparer.Ordinal))
            return new(MembershipRoleChangeStatus.Forbidden);

        var state = await transaction.ReadMembershipAsync(organizationId, membershipId, cancellationToken);

        if (state is null)
            return new(MembershipRoleChangeStatus.Inaccessible);

        if (state.Version != expectedVersion)
            return new(MembershipRoleChangeStatus.PreconditionFailed);

        switch (state.Membership.EvaluateRoleChange(roleCode))
        {
            case MembershipRoleChangeDecision.OwnerRoleReserved:
                return new(MembershipRoleChangeStatus.OwnerRoleReserved);
            case MembershipRoleChangeDecision.OwnerMembershipProtected:
                return new(MembershipRoleChangeStatus.OwnerMembershipProtected);
            case MembershipRoleChangeDecision.Eligible:
                break;
            default:
                throw new InvalidOperationException("Unknown membership role change decision.");
        }

        var rolePermissions = await transaction.ReadRolePermissionsAsync(roleCode, cancellationToken);

        if (!PermissionDelegation.CanAssignRole(roleCode, actor.Permissions, rolePermissions))
            return new(MembershipRoleChangeStatus.Forbidden);

        if (state.Membership.RoleCode == roleCode)
            return new(MembershipRoleChangeStatus.Unchanged, state.Version);

        var version = checked(state.Version + 1);
        await transaction.ChangeRoleAsync(state.Membership, actor.UserId, roleCode, expectedVersion, correlationId, cancellationToken);
        return new(MembershipRoleChangeStatus.Updated, version);
    }
}
