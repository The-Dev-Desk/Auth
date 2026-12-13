using Identity.Application.Features.Catalog;
using Identity.Domain;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Catalog;

/// <summary>Reads persisted roles and permissions restricted to the supported default catalog.</summary>
/// <remarks>Initializes the persisted catalog reader.</remarks>
/// <param name="db">The authentication database context.</param>
internal sealed class CatalogReader(IdentityDbContext db) : ICatalogReader
{
    private readonly IdentityDbContext db = db;
    private static readonly string[] RoleCodes = [.. DefaultRolePermissions.Catalog.Keys];
    private static readonly string[] PermissionCodes = [.. DefaultRolePermissions.Catalog.Values.SelectMany(x => x).Distinct(StringComparer.Ordinal)];

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoleDetails>> GetRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Set<Role>().AsNoTracking().Where(x => RoleCodes.Contains(x.Code)).OrderBy(x => x.Code).ToListAsync(cancellationToken);
        var grants = await (from role in db.Set<Role>().AsNoTracking()
                            join grant in db.Set<RolePermission>().AsNoTracking() on role.Id equals grant.RoleId
                            join permission in db.Set<Permission>().AsNoTracking() on grant.PermissionId equals permission.Id
                            where RoleCodes.Contains(role.Code) && PermissionCodes.Contains(permission.Code)
                            select new { role.Id, permission.Code }).ToListAsync(cancellationToken);
        return [.. roles.Select(role => new RoleDetails(role.Id, role.Code,
            [.. grants.Where(grant => grant.Id == role.Id).Select(grant => grant.Code).Order(StringComparer.Ordinal)]))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PermissionDetails>> GetPermissionsAsync(CancellationToken cancellationToken) =>
        await db.Set<Permission>().AsNoTracking().Where(x => PermissionCodes.Contains(x.Code)).OrderBy(x => x.Code)
            .Select(x => new PermissionDetails(x.Id, x.Code)).ToListAsync(cancellationToken);
}
