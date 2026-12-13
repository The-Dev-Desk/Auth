namespace Identity.Domain;

/// <summary>Evaluates delegation against current, caller-supplied tenant grants.</summary>
public static class PermissionDelegation
{
    /// <summary>Checks whether every requested permission is included in the actor's supplied grants.</summary>
    /// <param name="actorPermissions">The actor's current permission codes.</param>
    /// <param name="requestedPermissions">The permission codes to delegate.</param>
    /// <returns><see langword="true"/> if all requested permissions are present, using ordinal comparison.</returns>
    /// <exception cref="ArgumentNullException">A permission collection is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A permission code is null or whitespace.</exception>
    public static bool CanGrant(IEnumerable<string> actorPermissions, IEnumerable<string> requestedPermissions)
    {
        ArgumentNullException.ThrowIfNull(actorPermissions);
        ArgumentNullException.ThrowIfNull(requestedPermissions);

        var actorGrants = ValidatePermissions(actorPermissions, nameof(actorPermissions));
        var requestedGrants = ValidatePermissions(requestedPermissions, nameof(requestedPermissions));

        return requestedGrants.IsSubsetOf(actorGrants);
    }

    /// <summary>Checks whether the actor can delegate the supplied permissions for a fixed, non-owner role.</summary>
    /// <param name="roleCode">The fixed role code to assign.</param>
    /// <param name="actorPermissions">The actor's current permission codes.</param>
    /// <param name="rolePermissions">The requested role's current permission codes.</param>
    /// <returns><see langword="true"/> if the role is not Owner and all supplied role permissions are present in the actor's grants.</returns>
    /// <exception cref="ArgumentNullException">The role code or a permission collection is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The role code is invalid or a permission code is null or whitespace.</exception>
    public static bool CanAssignRole(
        string roleCode,
        IEnumerable<string> actorPermissions,
        IEnumerable<string> rolePermissions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roleCode);

        if (!DefaultRolePermissions.Catalog.ContainsKey(roleCode))
        {
            throw new ArgumentException("The role is not part of the fixed role catalog.", nameof(roleCode));
        }

        var hasRequiredGrants = CanGrant(actorPermissions, rolePermissions);

        return roleCode != RoleCodes.Owner && hasRequiredGrants;
    }

    private static HashSet<string> ValidatePermissions(IEnumerable<string> permissions, string parameterName)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (var permission in permissions)
        {
            if (string.IsNullOrWhiteSpace(permission))
            {
                throw new ArgumentException("Permission codes must not be null or whitespace.", parameterName);
            }

            result.Add(permission);
        }

        return result;
    }
}
