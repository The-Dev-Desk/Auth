using System.Collections.Frozen;

namespace Identity.Domain;

/// <summary>Provides lookup of tenant permission codes from the default role catalog.</summary>
public static class TenantPermissionCatalog
{
    private static readonly FrozenSet<string> Codes = DefaultRolePermissions.Catalog.Values
        .SelectMany(permissions => permissions).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Checks whether a permission code is present in the default tenant catalog.</summary>
    /// <param name="permission">The permission code to look up.</param>
    /// <returns><see langword="true"/> if the code is present using ordinal comparison.</returns>
    public static bool Contains(string? permission) => permission is not null && Codes.Contains(permission);
}
