namespace Identity.Contracts.V1.Catalog;

/// <summary>Contains a permission from the fixed catalog.</summary>
/// <param name="Id">The permission identifier.</param>
/// <param name="Code">The permission code.</param>
public sealed record PermissionResponse(Guid Id, string Code);
