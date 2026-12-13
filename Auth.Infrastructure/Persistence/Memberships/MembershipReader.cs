using Auth.Application.Features.Memberships;
using Auth.Application.Pagination;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Auth.Infrastructure.Persistence.Pagination;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Memberships;

/// <summary>Reads tenant-scoped membership information from the database.</summary>
internal sealed class MembershipReader : IMembershipReader
{
    private readonly AuthDbContext db;

    /// <summary>Initializes the tenant membership reader.</summary>
    /// <param name="db">The authentication database context.</param>
    public MembershipReader(AuthDbContext db) => this.db = db;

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
}
