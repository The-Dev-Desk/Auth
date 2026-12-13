using Auth.Application.Features.Catalog;
using Auth.Domain;
using Auth.Infrastructure.Persistence.Database;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence.Catalog;

/// <summary>Reads persisted roles and permissions restricted to the supported default catalog.</summary>
internal sealed class CatalogReader : ICatalogReader
{
    private readonly AuthDbContext db;

    /// <summary>Initializes the persisted catalog reader.</summary>
    /// <param name="db">The authentication database context.</param>
    public CatalogReader(AuthDbContext db) => this.db = db;

    private static readonly string[] RoleCodes = DefaultRolePermissions.Catalog.Keys.ToArray();
    private static readonly string[] PermissionCodes = DefaultRolePermissions.Catalog.Values.SelectMany(x => x)
        .Distinct(StringComparer.Ordinal).ToArray();

    /// <inheritdoc />
    public async Task<IReadOnlyList<RoleDetails>> GetRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Set<Role>().AsNoTracking().Where(x => RoleCodes.Contains(x.Code)).OrderBy(x => x.Code).ToListAsync(cancellationToken);
        var grants = await (from role in db.Set<Role>().AsNoTracking()
                            join grant in db.Set<RolePermission>().AsNoTracking() on role.Id equals grant.RoleId
                            join permission in db.Set<Permission>().AsNoTracking() on grant.PermissionId equals permission.Id
                            where RoleCodes.Contains(role.Code) && PermissionCodes.Contains(permission.Code)
                            select new { role.Id, permission.Code }).ToListAsync(cancellationToken);
        return roles.Select(role => new RoleDetails(role.Id, role.Code,
            grants.Where(grant => grant.Id == role.Id).Select(grant => grant.Code).Order(StringComparer.Ordinal).ToArray())).ToArray();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PermissionDetails>> GetPermissionsAsync(CancellationToken cancellationToken) =>
        await db.Set<Permission>().AsNoTracking().Where(x => PermissionCodes.Contains(x.Code)).OrderBy(x => x.Code)
            .Select(x => new PermissionDetails(x.Id, x.Code)).ToListAsync(cancellationToken);
}
