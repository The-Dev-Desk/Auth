using Identity.Domain.Memberships;

namespace Identity.Application.Features.Memberships;

/// <summary>Contains a locked membership and its persisted concurrency version.</summary>
/// <param name="Membership">The current membership.</param>
/// <param name="Version">The persisted membership version.</param>
public sealed record MembershipState(Membership Membership, long Version);
