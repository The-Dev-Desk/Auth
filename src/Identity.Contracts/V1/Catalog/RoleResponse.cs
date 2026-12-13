namespace Identity.Contracts.V1.Catalog;

/// <summary>Contains a fixed role and its permissions.</summary>
/// <param name="Id">The role identifier.</param>
/// <param name="Code">The fixed role code.</param>
/// <param name="Permissions">The role's permission codes.</param>
public sealed record RoleResponse(Guid Id, string Code, IReadOnlyList<string> Permissions);
