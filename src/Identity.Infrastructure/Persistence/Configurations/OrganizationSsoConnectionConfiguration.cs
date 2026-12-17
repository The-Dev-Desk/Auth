using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures unique organization and provider-connection bindings.</summary>
internal sealed class OrganizationSsoConnectionConfiguration : IEntityTypeConfiguration<OrganizationSsoConnection>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OrganizationSsoConnection> connections)
    {
        connections.ToTable("OrganizationSsoConnections", table =>
        {
            table.HasCheckConstraint("CK_OrganizationSsoConnections_Status",
                "[Status] IN (N'pending', N'active', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
            table.HasCheckConstraint("CK_OrganizationSsoConnections_ActiveId",
                "[Status] <> N'active' OR [ConnectionId] IS NOT NULL");
        });
        connections.HasKey(x => x.OrganizationId);
        connections.Property(x => x.OrganizationId).ValueGeneratedNever();
        connections.Property(x => x.ConnectionName).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        connections.Property(x => x.ConnectionId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        connections.Property(x => x.Status).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").IsRequired();
        connections.Property(x => x.Version).HasDefaultValue(0L).IsConcurrencyToken();
        connections.HasIndex(x => x.ConnectionName).IsUnique();
        connections.HasIndex(x => x.ConnectionId).IsUnique().HasFilter("[ConnectionId] IS NOT NULL");
        connections.HasOne<Organization>().WithOne().HasForeignKey<OrganizationSsoConnection>(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
