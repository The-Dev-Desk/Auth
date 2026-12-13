using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures ordinal issuer and event identifiers for provider-event deduplication.</summary>
internal sealed class ProviderEventReceiptConfiguration : IEntityTypeConfiguration<ProviderEventReceipt>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ProviderEventReceipt> receipts)
    {
        receipts.ToTable("ProviderEventReceipts", table =>
        {
            table.HasCheckConstraint("CK_ProviderEventReceipts_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
            table.HasCheckConstraint("CK_ProviderEventReceipts_EventId", "DATALENGTH([EventId]) BETWEEN 2 AND 257 AND SUBSTRING([EventId], DATALENGTH([EventId]), 1) = 0x01");
        });
        receipts.HasKey(x => new { x.Issuer, x.EventId });
        receipts.Property(x => x.Issuer).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(513)");
        receipts.Property(x => x.EventId).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(257)");
    }
}
