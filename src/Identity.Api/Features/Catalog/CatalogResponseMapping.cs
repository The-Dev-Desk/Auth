using Identity.Application.Features.Catalog;
using Identity.Contracts.V1.Catalog;

namespace Identity.Api.Features.Catalog;

/// <summary>Maps application catalog projections to API response contracts.</summary>
internal static class CatalogResponseMapping
{
    /// <summary>Converts a role projection to its API response.</summary>
    /// <param name="value">The role projection.</param>
    /// <returns>The corresponding role response.</returns>
    internal static RoleResponse ToResponse(this RoleDetails value) =>
        new(value.Id, value.Code, value.Permissions);

    /// <summary>Converts a permission projection to its API response.</summary>
    /// <param name="value">The permission projection.</param>
    /// <returns>The corresponding permission response.</returns>
    internal static PermissionResponse ToResponse(this PermissionDetails value) =>
        new(value.Id, value.Code);
}
