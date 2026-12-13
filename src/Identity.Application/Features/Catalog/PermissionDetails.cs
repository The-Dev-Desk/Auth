namespace Identity.Application.Features.Catalog;

/// <summary>Contains a permission from the fixed catalog.</summary>
/// <param name="Id">The permission identifier.</param>
/// <param name="Code">The permission code.</param>
public sealed record PermissionDetails(Guid Id, string Code);
