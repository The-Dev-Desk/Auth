namespace Identity.Domain.Memberships;

/// <summary>Represents a user's membership in an organization.</summary>
public sealed class Membership
{
    /// <summary>Creates a membership from its current domain state.</summary>
    /// <param name="id">The membership identifier.</param>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="userId">The member's user identifier.</param>
    /// <param name="roleCode">The current role code.</param>
    /// <param name="isActive">Whether the membership is active.</param>
    /// <exception cref="ArgumentException">A membership, organization, or user identifier is empty.</exception>
    /// <exception cref="ArgumentNullException">The role code is null.</exception>
    public Membership(Guid id, Guid organizationId, Guid userId, string roleCode, bool isActive)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("The membership ID must not be empty.", nameof(id));

        if (organizationId == Guid.Empty)
            throw new ArgumentException("The organization ID must not be empty.", nameof(organizationId));

        if (userId == Guid.Empty)
            throw new ArgumentException("The user ID must not be empty.", nameof(userId));

        ArgumentNullException.ThrowIfNull(roleCode);

        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        RoleCode = roleCode;
        IsActive = isActive;
    }

    /// <summary>Gets the membership identifier.</summary>
    public Guid Id { get; }

    /// <summary>Gets the organization identifier.</summary>
    public Guid OrganizationId { get; }

    /// <summary>Gets the member's user identifier.</summary>
    public Guid UserId { get; }

    /// <summary>Gets the current role code.</summary>
    public string RoleCode { get; }

    /// <summary>Gets whether the membership is active.</summary>
    public bool IsActive { get; }

    /// <summary>Evaluates removal against ownership and the user's membership count.</summary>
    /// <param name="organizationOwnerUserId">The current organization's owner.</param>
    /// <param name="memberOrganizationCount">The number of organizations the user belongs to.</param>
    /// <returns>The applicable removal decision.</returns>
    /// <exception cref="ArgumentException">The organization owner identifier is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The membership count is less than one.</exception>
    public MembershipRemovalDecision EvaluateRemoval(Guid organizationOwnerUserId, int memberOrganizationCount)
    {
        if (organizationOwnerUserId == Guid.Empty)
            throw new ArgumentException("The organization owner ID must not be empty.", nameof(organizationOwnerUserId));

        if (memberOrganizationCount < 1)
            throw new ArgumentOutOfRangeException(nameof(memberOrganizationCount), "The member must belong to at least one organization.");

        if (organizationOwnerUserId == UserId)
            return MembershipRemovalDecision.OwnerRemovalProhibited;

        if (memberOrganizationCount == 1)
            return MembershipRemovalDecision.LastMembershipProhibited;

        return MembershipRemovalDecision.Allowed;
    }

    /// <summary>Evaluates owner protections before an ordinary role change.</summary>
    /// <param name="roleCode">The proposed role code.</param>
    /// <returns>Whether owner protections permit the operation to continue.</returns>
    /// <exception cref="ArgumentException">The proposed role is not part of the fixed role catalog.</exception>
    public MembershipRoleChangeDecision EvaluateRoleChange(string roleCode)
    {
        if (string.IsNullOrWhiteSpace(roleCode) || !DefaultRolePermissions.Catalog.ContainsKey(roleCode))
            throw new ArgumentException("The role is not part of the fixed role catalog.", nameof(roleCode));

        if (roleCode == RoleCodes.Owner)
            return MembershipRoleChangeDecision.OwnerRoleReserved;

        if (RoleCode == RoleCodes.Owner)
            return MembershipRoleChangeDecision.OwnerMembershipProtected;

        return MembershipRoleChangeDecision.Eligible;
    }
}
