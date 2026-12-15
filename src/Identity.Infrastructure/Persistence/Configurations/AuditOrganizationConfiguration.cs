using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures audit-only organization keys.</summary>
internal sealed class AuditOrganizationConfiguration : IEntityTypeConfiguration<AuditOrganization>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<AuditOrganization> organizations)
    {
        organizations.ToTable("AuditOrganizations");
        organizations.HasKey(x => x.Id);
        organizations.Property(x => x.Id).ValueGeneratedNever();
    }
}
