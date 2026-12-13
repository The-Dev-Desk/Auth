using System.Reflection;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests.Authorization;

/// <summary>Verifies the default role permission matrix and delegation rules.</summary>
public class PermissionRulesTests
{
    /// <summary>Checks default role permissions match the approved catalog.</summary>
    [Fact]
    public void DefaultCatalogMatchesApprovedPermissionMatrix()
    {
        string[] read = ["organization.read", "user.read", "membership.read"];
        string[] manager = [.. read, "membership.write", "invitation.read", "invitation.write"];
        string[] admin = [.. manager, "organization.write", "user.write", "user.delete", "audit.read"];

        Assert.Equal(1, DefaultRolePermissions.Version);
        Assert.Equal(5, DefaultRolePermissions.Catalog.Count);
        Assert.True(DefaultRolePermissions.Catalog[RoleCodes.Owner].SetEquals(admin));
        Assert.True(DefaultRolePermissions.Catalog[RoleCodes.Admin].SetEquals(admin));
        Assert.True(DefaultRolePermissions.Catalog[RoleCodes.Manager].SetEquals(manager));
        Assert.True(DefaultRolePermissions.Catalog[RoleCodes.User].SetEquals(read));
        Assert.True(DefaultRolePermissions.Catalog[RoleCodes.ReadOnly].SetEquals(read));
    }

    /// <summary>Checks every declared tenant permission is granted by a default role.</summary>
    [Fact]
    public void EveryTenantPermissionIsGrantedToAtLeastOneDefaultRole()
    {
        var permissionCodes = typeof(PermissionCodes.Tenant)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => Assert.IsType<string>(field.GetRawConstantValue()))
            .ToArray();
        var grantedPermissions = DefaultRolePermissions.Catalog.Values.SelectMany(permissions => permissions)
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(permissionCodes);
        Assert.All(permissionCodes, permission => Assert.Contains(permission, grantedPermissions));
    }

    /// <summary>Checks delegation requires all requested permissions with exact casing.</summary>
    [Fact]
    public void DelegationRequiresEveryRequestedPermissionWithExactCasing()
    {
        string[] grants = ["user.read", "membership.write"];

        Assert.True(PermissionDelegation.CanGrant(grants, ["user.read"]));
        Assert.True(PermissionDelegation.CanGrant(grants, []));
        Assert.False(PermissionDelegation.CanGrant(grants, ["user.read", "user.write"]));
        Assert.False(PermissionDelegation.CanGrant(grants, ["User.Read"]));
    }

    /// <summary>Checks owner assignment is prohibited and other roles cannot exceed actor grants.</summary>
    [Fact]
    public void OwnerCannotBeAssignedAndOtherRolesCannotExceedActorsGrants()
    {
        string[] grants = ["user.read"];

        Assert.False(PermissionDelegation.CanAssignRole(RoleCodes.Owner, grants, grants));
        Assert.True(PermissionDelegation.CanAssignRole(RoleCodes.User, grants, grants));
        Assert.False(PermissionDelegation.CanAssignRole(RoleCodes.Admin, grants, ["user.read", "user.write"]));
        Assert.Throws<ArgumentException>(() => PermissionDelegation.CanAssignRole("Unknown", grants, grants));
    }

    /// <summary>Checks null and blank permission inputs are rejected.</summary>
    [Fact]
    public void DelegationRejectsInvalidPermissionInputs()
    {
        Assert.Throws<ArgumentNullException>(() => PermissionDelegation.CanGrant(null!, []));
        Assert.Throws<ArgumentNullException>(() => PermissionDelegation.CanGrant([], null!));
        Assert.Throws<ArgumentException>(() => PermissionDelegation.CanGrant([" "], []));
        Assert.Throws<ArgumentException>(() => PermissionDelegation.CanGrant([], [""]));
    }
}
