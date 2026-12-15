namespace Identity.Application.Features.Users.Deletion;

/// <summary>Describes whether an account deletion can proceed.</summary>
/// <param name="Status">The preparation outcome.</param>
/// <param name="UserId">The local user identifier, when ready.</param>
/// <param name="OperationId">The stable deletion operation identifier, when ready.</param>
public sealed record AccountDeletionPreparation(AccountDeletionPreparationStatus Status, Guid? UserId = null, Guid? OperationId = null);

/// <summary>Represents an account deletion preparation outcome.</summary>
public enum AccountDeletionPreparationStatus
{
    /// <summary>The account is inaccessible.</summary>
    Inaccessible,
    /// <summary>The account owns at least one organization.</summary>
    OwnershipTransferRequired,
    /// <summary>The local account is blocked and provider deletion may proceed.</summary>
    Ready
}
