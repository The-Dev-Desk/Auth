namespace Identity.Domain.Organizations;

/// <summary>Describes the outcome of an ownership-transfer invariant check.</summary>
public enum OwnershipTransferDecision
{
    /// <summary>The supplied state permits the transfer.</summary>
    Allowed,

    /// <summary>The organization is not active.</summary>
    OrganizationInactive,

    /// <summary>The current owner's membership is not active.</summary>
    CurrentOwnerInactive,

    /// <summary>The target user is already the owner.</summary>
    AlreadyOwner,

    /// <summary>The target user or membership is missing or inactive.</summary>
    TargetNotActive
}
