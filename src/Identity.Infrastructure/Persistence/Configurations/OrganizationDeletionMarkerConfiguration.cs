using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures immutable organization deletion markers.</summary>
internal sealed class OrganizationDeletionMarkerConfiguration : IEntityTypeConfiguration<OrganizationDeletionMarker>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OrganizationDeletionMarker> markers)
    {
        markers.ToTable("OrganizationDeletionMarkers");
        markers.HasKey(x => x.OperationId);
        markers.Property(x => x.OperationId).ValueGeneratedNever();
        markers.HasIndex(x => x.OrganizationId).IsUnique();
        markers.HasOne<AuditOrganization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
