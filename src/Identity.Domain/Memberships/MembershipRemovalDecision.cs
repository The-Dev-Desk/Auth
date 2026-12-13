namespace Identity.Domain.Memberships;

/// <summary>Describes whether a membership may be removed.</summary>
public enum MembershipRemovalDecision
{
    /// <summary>The membership can be removed.</summary>
    Allowed,

    /// <summary>The organization owner cannot be removed.</summary>
    OwnerRemovalProhibited,

    /// <summary>The user's last membership cannot be removed.</summary>
    LastMembershipProhibited
}
