namespace Identity.Contracts.V1.Organizations;

/// <summary>Requests a transfer of organization ownership.</summary>
/// <param name="NewOwnerUserId">The proposed new owner's user identifier.</param>
/// <param name="Reason">The reason for the transfer.</param>
public sealed record TransferOwnershipRequest(Guid NewOwnerUserId, string Reason);
