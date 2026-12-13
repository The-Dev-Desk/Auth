using Identity.Domain;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures unique ordinal role codes and seeds the default role catalog.</summary>
internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Role> roles)
    {
        roles.ToTable("Roles", table => table.HasCheckConstraint("CK_Roles_Code", "DATALENGTH([Code]) = DATALENGTH(RTRIM([Code]))"));
        roles.HasKey(x => x.Id);
        roles.Property(x => x.Id).ValueGeneratedNever();
        roles.Property(x => x.Code).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2").IsRequired();
        roles.HasAlternateKey(x => x.Code);
        roles.HasData([.. DefaultRolePermissions.Catalog.Keys.Select(code => new Role
        {
            Id = CatalogSeedId.Create("role", code),
            Code = code
        })]);
    }
}
