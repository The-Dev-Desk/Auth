using Identity.Application.Features.Memberships;
using Identity.Application.Pagination;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Memberships;

/// <summary>Reads tenant-scoped membership information from the database.</summary>
/// <remarks>Initializes the tenant membership reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class MembershipReader(IdentityDbContext db) : IMembershipReader
{
    private readonly IdentityDbContext db = db;

    /// <inheritdoc />
    public async Task<TenantPage<MembershipDetails>> MembershipsAsync(Guid organizationId, Guid? after, int pageSize, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, pageSize);

        var query = db.Set<Membership>().AsNoTracking().Where(x => x.OrganizationId == organizationId);

        if (after.HasValue)
            query = query.Where(x => x.Id.CompareTo(after.Value) > 0);

        var rows = await query.OrderBy(x => x.Id).Take(pageSize + 1)
            .Select(x => new MembershipDetails(x.Id, x.UserId, x.RoleCode, x.IsActive, x.Version)).ToListAsync(cancellationToken);
        return TenantReadPage.Create(rows, pageSize, x => x.Id);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MembershipDetails>> MembershipsForUsersAsync(Guid organizationId, IReadOnlyList<Guid> userIds, CancellationToken cancellationToken)
    {
        TenantReadPage.Validate(organizationId, 1);
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count is < 1 or > 25 || userIds.Any(id => id == Guid.Empty))
            throw new ArgumentException("Supply between 1 and 25 valid user IDs.", nameof(userIds));

        return await db.Set<Membership>().AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && userIds.Contains(x.UserId))
            .OrderBy(x => x.Id)
            .Select(x => new MembershipDetails(x.Id, x.UserId, x.RoleCode, x.IsActive, x.Version))
            .ToListAsync(cancellationToken);
    }
}
