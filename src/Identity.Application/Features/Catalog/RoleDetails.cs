namespace Identity.Application.Features.Catalog;

/// <summary>Contains a fixed role and its current permission codes.</summary>
/// <param name="Id">The role identifier.</param>
/// <param name="Code">The fixed role code.</param>
/// <param name="Permissions">The role's permission codes.</param>
public sealed record RoleDetails(Guid Id, string Code, IReadOnlyList<string> Permissions);
