namespace Identity.Domain.Memberships;

/// <summary>Describes whether an ordinary role change may continue.</summary>
public enum MembershipRoleChangeDecision
{
    /// <summary>The role change can be evaluated against the actor's current grants.</summary>
    Eligible,

    /// <summary>The owner role cannot be assigned by an ordinary role change.</summary>
    OwnerRoleReserved,

    /// <summary>The owner membership cannot be changed by an ordinary role change.</summary>
    OwnerMembershipProtected
}
