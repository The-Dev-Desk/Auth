using Identity.Infrastructure.Persistence.Entities;
using DomainMembership = Identity.Domain.Memberships.Membership;

namespace Identity.Infrastructure.Persistence.Memberships;

/// <summary>Rehydrates domain memberships from persistence records.</summary>
internal static class MembershipMapping
{
    /// <summary>Creates a domain membership from the stored tenant, user, role, and active state.</summary>
    /// <param name="membership">The persisted membership.</param>
    /// <returns>The rehydrated domain membership.</returns>
    public static DomainMembership ToDomain(Membership membership) =>
        new(membership.Id, membership.OrganizationId, membership.UserId, membership.RoleCode, membership.IsActive);
}
