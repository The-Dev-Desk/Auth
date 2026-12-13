using Auth.Domain.Memberships;

namespace Auth.Application.Features.Organizations.TransferOwnership;

/// <summary>Contains locked target membership state for an ownership transfer.</summary>
/// <param name="Membership">The target user's membership.</param>
/// <param name="Version">The persisted membership version.</param>
public sealed record OwnershipTransferTarget(Membership Membership, long Version);
