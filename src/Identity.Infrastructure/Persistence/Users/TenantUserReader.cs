using Identity.Application.Features.Users;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Users;

/// <summary>Reads tenant-scoped user information from the database.</summary>
/// <remarks>Initializes a reader for active tenant memberships and their user profiles.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class TenantUserReader(IdentityDbContext db) : ITenantUserReader
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public async Task<TenantPage<TenantUserDetails>> UsersAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var query = from membership in db.Set<Membership>().AsNoTracking()
                    join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                    where membership.OrganizationId == organizationId && membership.IsActive
                    select new { user, membership };

        if (after.HasValue)
            query = query.Where(x => x.user.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.user.Id).Take(pageSize + 1)
            .Select(x => new TenantUserDetails(x.user.Id, x.user.Email, x.user.Status, x.membership.Version)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }

    /// <inheritdoc />
    public async Task<AlphabeticalPage<TenantUserDetails>> SearchUsersAsync(Guid organizationId, string search,
        AlphabeticalCursor? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var query = from membership in db.Set<Membership>().AsNoTracking()
                    join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                    where membership.OrganizationId == organizationId && membership.IsActive && user.Email.Contains(search)
                    select new { user, membership };

        if (after is not null)
            query = query.Where(x => string.Compare(x.user.Email, after.Value) > 0 ||
                (x.user.Email == after.Value && x.user.Id.CompareTo(after.Id) > 0));

        var rows = await query.OrderBy(x => x.user.Email).ThenBy(x => x.user.Id).Take(pageSize + 1)
            .Select(x => new TenantUserDetails(x.user.Id, x.user.Email, x.user.Status, x.membership.Version)).ToListAsync(cancellationToken);
        var next = rows.Count > pageSize ? new AlphabeticalCursor(rows[pageSize - 1].Email, rows[pageSize - 1].Id) : null;
        return new AlphabeticalPage<TenantUserDetails>([.. rows.Take(pageSize)], next);
    }

    /// <inheritdoc />
    public Task<TenantUserDetails?> UserAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, 1);

        if (userId == Guid.Empty)
            throw new ArgumentException("The user ID must not be empty.", nameof(userId));

        return (from membership in db.Set<Membership>().AsNoTracking()
                join user in db.Set<User>().AsNoTracking() on membership.UserId equals user.Id
                where membership.OrganizationId == organizationId && membership.UserId == userId && membership.IsActive
                select new TenantUserDetails(user.Id, user.Email, user.Status, membership.Version)).SingleOrDefaultAsync(cancellationToken);
    }
}
