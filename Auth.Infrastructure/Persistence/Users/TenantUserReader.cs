using Auth.Application.Features.Users;
using Auth.Application.Pagination;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Auth.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Users;

/// <summary>Reads tenant-scoped user information from the database.</summary>
internal sealed class TenantUserReader : ITenantUserReader
{
    private readonly AuthDbContext db;

    /// <summary>Initializes a reader for active tenant memberships and their user profiles.</summary>
    /// <param name="db">The authentication database context.</param>
    public TenantUserReader(AuthDbContext db) => this.db = db;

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
            .Select(x => new TenantUserDetails(x.user.Id, x.membership.TenantDisplayName ?? x.user.DisplayName,
                x.user.Email, x.user.Status, x.membership.Version)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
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
                select new TenantUserDetails(user.Id, membership.TenantDisplayName ?? user.DisplayName, user.Email, user.Status, membership.Version)).SingleOrDefaultAsync(cancellationToken);
    }
}
