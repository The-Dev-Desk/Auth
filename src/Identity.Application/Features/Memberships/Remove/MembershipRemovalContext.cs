namespace Identity.Application.Features.Memberships.Remove;

/// <summary>Contains locked state required to evaluate membership removal.</summary>
/// <param name="OwnerUserId">The organization owner's user identifier.</param>
/// <param name="MembershipCount">The number of memberships held by the target user.</param>
public sealed record MembershipRemovalContext(Guid OwnerUserId, int MembershipCount);
