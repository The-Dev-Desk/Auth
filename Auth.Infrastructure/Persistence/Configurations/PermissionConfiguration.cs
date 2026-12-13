using Auth.Domain;
using Auth.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>Configures unique permission codes and seeds the default permission catalog.</summary>
internal sealed class PermissionConfiguration : IEntityTypeConfiguration<Permission>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Permission> permissions)
    {
        permissions.ToTable("Permissions", table => table.HasCheckConstraint("CK_Permissions_Code", "DATALENGTH([Code]) = DATALENGTH(RTRIM([Code]))"));
        permissions.HasKey(x => x.Id);
        permissions.Property(x => x.Id).ValueGeneratedNever();
        permissions.Property(x => x.Code).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        permissions.HasIndex(x => x.Code).IsUnique();
        permissions.HasData(DefaultRolePermissions.Catalog.Values.SelectMany(x => x).Distinct(StringComparer.Ordinal)
            .Select(code => new Permission { Id = CatalogSeedId.Create("permission", code), Code = code }).ToArray());
    }
}
