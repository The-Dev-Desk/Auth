using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Authorization;

/// <summary>Reads persisted role grants under transaction-scoped update locks.</summary>
internal static class RolePermissions
{
    /// <summary>Locks the role and grant catalog and returns its permission codes.</summary>
    /// <param name="db">The database context with an active transaction.</param>
    /// <param name="roleCode">The persisted role code to resolve.</param>
    /// <param name="cancellationToken">The token used to cancel database operations.</param>
    /// <returns>The role's persisted permission codes.</returns>
    public static async Task<IReadOnlyList<string>> LockAndReadAsync(IdentityDbContext db, string roleCode, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Role checks require an active transaction.");

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT role.Id FROM dbo.Roles AS role WITH (UPDLOCK, HOLDLOCK)
            LEFT JOIN dbo.RolePermissions AS grants WITH (UPDLOCK, HOLDLOCK) ON grants.RoleId = role.Id
            LEFT JOIN dbo.Permissions AS permission WITH (UPDLOCK, HOLDLOCK) ON permission.Id = grants.PermissionId
            WHERE role.Code = {roleCode};
            """, cancellationToken);
        if (!await db.Set<Role>().AnyAsync(x => x.Code == roleCode, cancellationToken))
            throw new InvalidOperationException("The persisted role catalog is incomplete.");

        return await (from role in db.Set<Role>().AsNoTracking()
                      join grant in db.Set<RolePermission>().AsNoTracking() on role.Id equals grant.RoleId
                      join permission in db.Set<Permission>().AsNoTracking() on grant.PermissionId equals permission.Id
                      where role.Code == roleCode
                      select permission.Code).ToListAsync(cancellationToken);
    }
}
