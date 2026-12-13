namespace Identity.Application.Features.Memberships.Remove;

/// <summary>Describes the outcome of a membership removal.</summary>
public enum MembershipRemovalStatus
{
    /// <summary>The membership was removed.</summary>
    Removed,

    /// <summary>The membership or organization is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor lacks permission to remove the membership.</summary>
    Forbidden,

    /// <summary>The expected version does not match.</summary>
    PreconditionFailed,

    /// <summary>The owner membership cannot be removed.</summary>
    OwnerRemovalProhibited,

    /// <summary>The user's last membership cannot be removed.</summary>
    LastMembershipProhibited
}
