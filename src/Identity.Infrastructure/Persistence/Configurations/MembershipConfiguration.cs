using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures unique tenant memberships, role references, and optimistic concurrency.</summary>
internal sealed class MembershipConfiguration : IEntityTypeConfiguration<Membership>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Membership> memberships)
    {
        memberships.ToTable("Memberships", table =>
        {
            table.HasCheckConstraint("CK_Memberships_TenantDisplayName", "[TenantDisplayName] IS NULL OR LTRIM(RTRIM([TenantDisplayName])) <> N''");
            table.HasCheckConstraint("CK_Memberships_RoleCode", "DATALENGTH([RoleCode]) = DATALENGTH(RTRIM([RoleCode]))");
        });
        memberships.HasKey(x => x.Id);
        memberships.Property(x => x.Id).ValueGeneratedNever();
        memberships.Property(x => x.RoleCode).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2").IsRequired();
        memberships.Property(x => x.TenantDisplayName).HasMaxLength(200);
        memberships.Property(x => x.Version).HasDefaultValue(0L).IsConcurrencyToken();
        memberships.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
        memberships.HasIndex(x => new { x.UserId, x.OrganizationId });
        memberships.HasIndex(x => new { x.OrganizationId, x.RoleCode });
        memberships.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        memberships.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        memberships.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleCode).HasPrincipalKey(x => x.Code).OnDelete(DeleteBehavior.Restrict);
    }
}
