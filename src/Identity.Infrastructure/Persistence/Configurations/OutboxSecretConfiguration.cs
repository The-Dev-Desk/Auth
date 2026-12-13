using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures encrypted invitation secrets, delivery leases, and retry scheduling invariants.</summary>
internal sealed class OutboxSecretConfiguration : IEntityTypeConfiguration<OutboxSecret>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OutboxSecret> secrets)
    {
        secrets.ToTable("OutboxSecrets", table =>
        {
            table.HasCheckConstraint("CK_OutboxSecrets_Nonce", "DATALENGTH([Nonce]) = 12");
            table.HasCheckConstraint("CK_OutboxSecrets_Ciphertext", "DATALENGTH([Ciphertext]) = 32");
            table.HasCheckConstraint("CK_OutboxSecrets_Tag", "DATALENGTH([Tag]) = 16");
            table.HasCheckConstraint("CK_OutboxSecrets_KeyVersion", "LTRIM(RTRIM([KeyVersion])) <> N''");
            table.HasCheckConstraint("CK_OutboxSecrets_DeliveryStatus", "[DeliveryStatus] IN (N'pending', N'processing', N'failed') AND DATALENGTH([DeliveryStatus]) = DATALENGTH(RTRIM([DeliveryStatus])) AND [DeliveryAttempts] >= 0");
            table.HasCheckConstraint("CK_OutboxSecrets_DeliveryLease", "([DeliveryStatus] = N'processing' AND [DeliveryLeaseOwner] IS NOT NULL AND [DeliveryLeaseOwner] <> N'' AND [DeliveryLeaseUntil] IS NOT NULL) OR ([DeliveryStatus] <> N'processing' AND [DeliveryLeaseOwner] IS NULL AND [DeliveryLeaseUntil] IS NULL)");
        });
        secrets.HasKey(x => x.MessageId);
        secrets.Property(x => x.MessageId).ValueGeneratedNever();
        secrets.Property(x => x.KeyVersion).HasMaxLength(64).IsRequired();
        secrets.Property(x => x.Nonce).HasColumnType("varbinary(12)").IsRequired();
        secrets.Property(x => x.Ciphertext).HasColumnType("varbinary(32)").IsRequired();
        secrets.Property(x => x.Tag).HasColumnType("varbinary(16)").IsRequired();
        secrets.Property(x => x.DeliveryStatus).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").HasDefaultValue("pending").IsRequired();
        secrets.Property(x => x.DeliveryAttempts).HasDefaultValue(0);
        secrets.Property(x => x.DeliveryAvailableAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        secrets.Property(x => x.DeliveryLeaseOwner).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        secrets.Property(x => x.DeliveryLastError).HasMaxLength(64);
        secrets.HasIndex(x => new { x.DeliveryStatus, x.DeliveryAvailableAt });
        secrets.HasIndex(x => x.ExpiresAt);
        secrets.HasOne<Invitation>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.InvitationId })
            .HasPrincipalKey(x => new { x.OrganizationId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
