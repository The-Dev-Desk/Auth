using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures tenant status, ownership references, and concurrency revisions.</summary>
internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Organization> organizations)
    {
        organizations.ToTable("Organizations", table =>
        {
            table.HasCheckConstraint("CK_Organizations_Status",
                "[Status] IN (N'active', N'archived', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
            table.HasTrigger("TR_Organizations_AuditKey");
            table.UseSqlOutputClause(false);
        });
        organizations.HasKey(x => x.Id);
        organizations.Property(x => x.Id).ValueGeneratedNever();
        organizations.Property(x => x.Name).HasMaxLength(200).IsRequired();
        organizations.Property(x => x.Description).HasMaxLength(1000);
        organizations.Property(x => x.Status).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").IsRequired();
        organizations.Property(x => x.Version).HasDefaultValue(0L).IsConcurrencyToken();
        organizations.Property(x => x.InvariantRevision).HasDefaultValue(0L);
        organizations.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
