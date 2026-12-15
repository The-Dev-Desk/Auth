using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures audit storage, JSON constraints, and tenant and actor lookup indexes.</summary>
internal sealed class AuditRecordConfiguration : IEntityTypeConfiguration<AuditRecord>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<AuditRecord> audit)
    {
        audit.ToTable("AuditRecords", table =>
        {
            table.HasCheckConstraint("CK_AuditRecords_BeforeJson", "[BeforeJson] IS NULL OR ISJSON([BeforeJson]) = 1");
            table.HasCheckConstraint("CK_AuditRecords_AfterJson", "[AfterJson] IS NULL OR ISJSON([AfterJson]) = 1");
        });
        audit.HasKey(x => x.Id);
        audit.Property(x => x.Id).ValueGeneratedNever();
        audit.Property(x => x.ActorType).HasMaxLength(32).IsRequired();
        audit.Property(x => x.ActorId).HasMaxLength(512).IsRequired();
        audit.Property(x => x.Action).HasMaxLength(128).IsRequired();
        audit.Property(x => x.TargetType).HasMaxLength(64).IsRequired();
        audit.Property(x => x.TargetId).HasMaxLength(128).IsRequired();
        audit.Property(x => x.Reason).HasMaxLength(1000);
        audit.Property(x => x.CorrelationId).HasMaxLength(64).IsRequired();
        audit.HasOne<AuditOrganization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        audit.HasIndex(x => new { x.OrganizationId, x.OccurredAt });
        audit.HasIndex(x => new { x.ActorType, x.ActorId, x.OccurredAt });
    }
}
