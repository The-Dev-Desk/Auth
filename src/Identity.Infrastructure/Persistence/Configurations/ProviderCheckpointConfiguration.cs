using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures ordinal issuer checkpoints with validated URL storage and concurrency versions.</summary>
internal sealed class ProviderCheckpointConfiguration : IEntityTypeConfiguration<ProviderCheckpoint>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ProviderCheckpoint> checkpoints)
    {
        checkpoints.ToTable("ProviderIngestionCheckpoints", table =>
        {
            table.HasCheckConstraint("CK_ProviderIngestionCheckpoints_Url", "LTRIM(RTRIM([NextUrl])) <> N''");
            table.HasCheckConstraint("CK_ProviderIngestionCheckpoints_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
        });
        checkpoints.HasKey(x => x.Issuer);
        checkpoints.Property(x => x.Issuer).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(513)");
        checkpoints.Property(x => x.NextUrl).HasMaxLength(2048).IsRequired();
        checkpoints.Property(x => x.Version).HasDefaultValue(0L).IsConcurrencyToken();
    }
}
