using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures role-permission keys and seeds the default permission grants.</summary>
internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<RolePermission> grants)
    {
        grants.ToTable("RolePermissions");
        grants.HasKey(x => new { x.RoleId, x.PermissionId });
        grants.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        grants.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Restrict);
        grants.HasData(DefaultRolePermissions.Catalog.SelectMany(role => role.Value.Select(permission => new RolePermission
        {
            RoleId = CatalogSeedId.Create("role", role.Key),
            PermissionId = CatalogSeedId.Create("permission", permission)
        })));
    }
}
