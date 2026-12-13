namespace Identity.Application.Features.Memberships.ChangeRole;

/// <summary>Describes the outcome of a membership role change.</summary>
public enum MembershipRoleChangeStatus
{
    /// <summary>The role was updated.</summary>
    Updated,

    /// <summary>The membership already had the requested role.</summary>
    Unchanged,

    /// <summary>The membership or organization is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor lacks permission to make the change.</summary>
    Forbidden,

    /// <summary>The expected version does not match.</summary>
    PreconditionFailed,

    /// <summary>The owner role cannot be assigned by an ordinary role change.</summary>
    OwnerRoleReserved,

    /// <summary>The owner membership cannot be changed in this way.</summary>
    OwnerMembershipProtected
}
