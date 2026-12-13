namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Links a role to a permission in the authorization catalog.</summary>
public sealed class RolePermission
{
    /// <summary>Gets or sets the role identifier.</summary>
    public Guid RoleId { get; set; }

    /// <summary>Gets or sets the permission identifier.</summary>
    public Guid PermissionId { get; set; }
}
