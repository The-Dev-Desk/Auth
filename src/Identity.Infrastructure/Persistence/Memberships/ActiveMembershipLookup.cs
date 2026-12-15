using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Memberships;

/// <summary>Checks active organization membership by normalized email.</summary>
internal static class ActiveMembershipLookup
{
    /// <summary>Determines whether an active member has the specified normalized email.</summary>
    /// <param name="db">The authentication database context.</param>
    /// <param name="organizationId">The organization to search.</param>
    /// <param name="normalizedEmail">The normalized recipient email.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>Whether a matching active membership exists.</returns>
    internal static Task<bool> ExistsAsync(IdentityDbContext db, Guid organizationId, string normalizedEmail,
        CancellationToken cancellationToken) =>
        (from membership in db.Set<Membership>().AsNoTracking()
         join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
         where membership.OrganizationId == organizationId && membership.IsActive && user.NormalizedEmail == normalizedEmail
         select user.Id).AnyAsync(cancellationToken);
}
