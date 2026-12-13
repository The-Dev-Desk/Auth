namespace Identity.Application.Features.Catalog;

/// <summary>Reads the fixed role and permission catalog.</summary>
public interface ICatalogReader
{
    /// <summary>Reads the available roles and their permissions.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The fixed roles.</returns>
    Task<IReadOnlyList<RoleDetails>> GetRolesAsync(CancellationToken cancellationToken);
    /// <summary>Reads the available permissions.</summary>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>The permission catalog.</returns>
    Task<IReadOnlyList<PermissionDetails>> GetPermissionsAsync(CancellationToken cancellationToken);
}
