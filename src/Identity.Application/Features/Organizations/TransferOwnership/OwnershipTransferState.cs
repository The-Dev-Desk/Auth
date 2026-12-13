using Identity.Domain.Memberships;
using Identity.Domain.Organizations;

namespace Identity.Application.Features.Organizations.TransferOwnership;

/// <summary>Contains locked organization and owner state for an ownership transfer.</summary>
/// <param name="Organization">The current organization.</param>
/// <param name="Owner">The current owner's membership.</param>
/// <param name="OrganizationVersion">The persisted organization version.</param>
/// <param name="OwnerVersion">The persisted owner membership version.</param>
public sealed record OwnershipTransferState(Organization Organization, Membership Owner, long OrganizationVersion, long OwnerVersion);
