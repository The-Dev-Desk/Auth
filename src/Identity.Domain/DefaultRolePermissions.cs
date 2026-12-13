using System.Collections.Frozen;

namespace Identity.Domain;

/// <summary>Versioned seed data; live authorization must use current persisted grants.</summary>
public static class DefaultRolePermissions
{
    /// <summary>The version of the default role and permission seed data.</summary>
    public const int Version = 1;

    private static readonly string[] ReadOnlyPermissions =
    [
        PermissionCodes.Tenant.OrganizationRead,
        PermissionCodes.Tenant.UserRead,
        PermissionCodes.Tenant.MembershipRead
    ];

    private static readonly string[] ManagerPermissions =
    [
        .. ReadOnlyPermissions,
        PermissionCodes.Tenant.MembershipWrite,
        PermissionCodes.Tenant.InvitationRead,
        PermissionCodes.Tenant.InvitationWrite
    ];

    private static readonly string[] AdminPermissions =
    [
        .. ManagerPermissions,
        PermissionCodes.Tenant.OrganizationWrite,
        PermissionCodes.Tenant.UserWrite,
        PermissionCodes.Tenant.UserDelete,
        PermissionCodes.Tenant.AuditRead
    ];

    /// <summary>Gets the default permission codes for each fixed role.</summary>
    public static FrozenDictionary<string, FrozenSet<string>> Catalog { get; } =
        new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
        {
            [RoleCodes.Owner] = AdminPermissions.ToFrozenSet(StringComparer.Ordinal),
            [RoleCodes.Admin] = AdminPermissions.ToFrozenSet(StringComparer.Ordinal),
            [RoleCodes.Manager] = ManagerPermissions.ToFrozenSet(StringComparer.Ordinal),
            [RoleCodes.User] = ReadOnlyPermissions.ToFrozenSet(StringComparer.Ordinal),
            [RoleCodes.ReadOnly] = ReadOnlyPermissions.ToFrozenSet(StringComparer.Ordinal)
        }.ToFrozenDictionary(StringComparer.Ordinal);
}
