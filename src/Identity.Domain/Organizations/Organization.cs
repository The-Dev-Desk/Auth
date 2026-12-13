using Identity.Domain.Memberships;

namespace Identity.Domain.Organizations;

/// <summary>Represents organization state needed to evaluate ownership changes.</summary>
public sealed class Organization
{
    /// <summary>Creates an organization from its current domain state.</summary>
    /// <param name="id">The organization identifier.</param>
    /// <param name="ownerUserId">The current owner's user identifier.</param>
    /// <param name="isActive">Whether the organization is active.</param>
    /// <exception cref="ArgumentException">The organization or owner identifier is empty.</exception>
    public Organization(Guid id, Guid ownerUserId, bool isActive)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("The organization ID must not be empty.", nameof(id));

        if (ownerUserId == Guid.Empty)
            throw new ArgumentException("The owner user ID must not be empty.", nameof(ownerUserId));

        Id = id;
        OwnerUserId = ownerUserId;
        IsActive = isActive;
    }

    /// <summary>Gets the organization identifier.</summary>
    public Guid Id { get; }

    /// <summary>Gets the current owner's user identifier.</summary>
    public Guid OwnerUserId { get; }

    /// <summary>Gets whether the organization is active.</summary>
    public bool IsActive { get; }

    /// <summary>Evaluates an ownership transfer against transactionally consistent membership state.</summary>
    /// <param name="ownerMembership">The current owner's membership.</param>
    /// <param name="targetUserId">The proposed owner's user identifier.</param>
    /// <param name="targetMembership">The proposed owner's membership, if one exists.</param>
    /// <param name="targetUserIsActive">Whether the proposed owner's user account is active.</param>
    /// <param name="reason">The reason for the transfer.</param>
    /// <returns>The ownership transfer decision.</returns>
    /// <remarks>This decision does not authorize the caller or persist the transfer.</remarks>
    /// <exception cref="ArgumentNullException">The owner membership or reason is null.</exception>
    /// <exception cref="ArgumentException">The target identifier is empty, the reason is whitespace, or the membership state is inconsistent.</exception>
    public OwnershipTransferDecision EvaluateOwnershipTransfer(Membership ownerMembership, Guid targetUserId,
        Membership? targetMembership, bool targetUserIsActive, string reason)
    {
        if (targetUserId == Guid.Empty)
            throw new ArgumentException("The target user ID must not be empty.", nameof(targetUserId));

        ArgumentNullException.ThrowIfNull(ownerMembership);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (ownerMembership.OrganizationId != Id || ownerMembership.UserId != OwnerUserId ||
            ownerMembership.RoleCode != RoleCodes.Owner)
            throw new ArgumentException("The owner membership does not match the organization owner.", nameof(ownerMembership));

        if (targetMembership is not null &&
            (targetMembership.OrganizationId != Id || targetMembership.UserId != targetUserId ||
             string.IsNullOrWhiteSpace(targetMembership.RoleCode) ||
             !DefaultRolePermissions.Catalog.ContainsKey(targetMembership.RoleCode)))
            throw new ArgumentException("The target membership does not match the requested organization and user or has an invalid role.", nameof(targetMembership));

        if (targetMembership is not null && targetUserId == OwnerUserId &&
            (targetMembership.OrganizationId != ownerMembership.OrganizationId || targetMembership.UserId != ownerMembership.UserId ||
             targetMembership.RoleCode != ownerMembership.RoleCode || targetMembership.IsActive != ownerMembership.IsActive))
            throw new ArgumentException("The target membership conflicts with the owner membership.", nameof(targetMembership));

        if (targetMembership is not null && targetUserId != OwnerUserId && targetMembership.RoleCode == RoleCodes.Owner)
            throw new ArgumentException("A different membership cannot have the owner role.", nameof(targetMembership));

        if (!IsActive)
            return OwnershipTransferDecision.OrganizationInactive;

        if (!ownerMembership.IsActive)
            return OwnershipTransferDecision.CurrentOwnerInactive;

        if (targetUserId == OwnerUserId)
            return OwnershipTransferDecision.AlreadyOwner;

        if (targetMembership is null || !targetMembership.IsActive || !targetUserIsActive)
            return OwnershipTransferDecision.TargetNotActive;

        return OwnershipTransferDecision.Allowed;
    }
}
