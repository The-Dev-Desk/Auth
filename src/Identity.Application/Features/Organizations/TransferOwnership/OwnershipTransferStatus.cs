namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Describes the outcome of an organization ownership transfer.</summary>
public enum OwnershipTransferStatus
{
    /// <summary>Ownership was transferred.</summary>
    Transferred,

    /// <summary>The organization or relevant identity is inaccessible.</summary>
    Inaccessible,

    /// <summary>The actor is not permitted to transfer ownership.</summary>
    Forbidden,

    /// <summary>The expected version does not match.</summary>
    PreconditionFailed,

    /// <summary>The target cannot receive ownership.</summary>
    InvalidTarget,

    /// <summary>The target is already the owner.</summary>
    AlreadyOwner
}
