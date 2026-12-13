using Identity.Application.Features.Users.Current;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Users;

/// <summary>Resolves active provider-linked users and their active tenant memberships.</summary>
/// <remarks>Initializes the current-user store.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class CurrentUserStore(IdentityDbContext db) : ICurrentUserStore
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public Task<CurrentUserDetails?> FindAsync(string issuer, string subject, CancellationToken cancellationToken) =>
        (from identity in db.Set<ExternalIdentity>().AsNoTracking()
         join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
         where identity.Issuer == issuer && identity.Subject == subject && user.Status == "active"
         select new CurrentUserDetails(user.Id, user.DisplayName, user.Email)).SingleOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<TenantPage<CurrentUserOrganizationDetails>?> FindOrganizationsAsync(string issuer, string subject, Guid? after,
        int pageSize, CancellationToken cancellationToken)
    {
        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        if (await FindAsync(issuer, subject, cancellationToken) is null)
            return null;

        var query = from identity in db.Set<ExternalIdentity>().AsNoTracking()
                    join user in db.Set<User>().AsNoTracking() on identity.UserId equals user.Id
                    join membership in db.Set<Membership>().AsNoTracking() on user.Id equals membership.UserId
                    join organization in db.Set<Organization>().AsNoTracking() on membership.OrganizationId equals organization.Id
                    where identity.Issuer == issuer && identity.Subject == subject && user.Status == "active" &&
                          membership.IsActive && organization.Status == "active"
                    select new { Organization = organization, Membership = membership };

        if (after.HasValue)
            query = query.Where(row => row.Organization.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(row => row.Organization.Id).Take(pageSize + 1)
            .Select(row => new CurrentUserOrganizationDetails(row.Organization.Id, row.Organization.Name, row.Membership.Id, row.Membership.RoleCode))
            .ToListAsync(cancellationToken);

        Guid? next = rows.Count > pageSize ? rows[pageSize - 1].Id : null;
        return new TenantPage<CurrentUserOrganizationDetails>([.. rows.Take(pageSize)], next);
    }
}
