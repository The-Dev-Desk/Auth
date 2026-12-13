using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures idempotency hashes, ordinal operation keys, response JSON, and expiry indexes.</summary>
internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<IdempotencyRecord> idempotency)
    {
        idempotency.ToTable("IdempotencyRecords", table =>
        {
            table.HasCheckConstraint("CK_IdempotencyRecords_PrincipalHash", "DATALENGTH([PrincipalHash]) = 32");
            table.HasCheckConstraint("CK_IdempotencyRecords_RequestHash", "DATALENGTH([RequestHash]) = 32");
            table.HasCheckConstraint("CK_IdempotencyRecords_ResponseJson", "ISJSON([ResponseJson]) = 1");
            table.HasCheckConstraint("CK_IdempotencyRecords_Operation", "DATALENGTH([Operation]) BETWEEN 2 AND 129 AND SUBSTRING([Operation], DATALENGTH([Operation]), 1) = 0x01");
            table.HasCheckConstraint("CK_IdempotencyRecords_Key", "DATALENGTH([Key]) BETWEEN 2 AND 129 AND SUBSTRING([Key], DATALENGTH([Key]), 1) = 0x01");
        });
        idempotency.HasKey(x => x.Id);
        idempotency.Property(x => x.Id).ValueGeneratedNever();
        idempotency.Property(x => x.PrincipalHash).HasColumnType("varbinary(32)").IsRequired();
        idempotency.Property(x => x.RequestHash).HasColumnType("varbinary(32)").IsRequired();
        idempotency.Property(x => x.Operation).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(129)").IsRequired();
        idempotency.Property(x => x.Key).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(129)").IsRequired();
        idempotency.Property(x => x.ResponseJson).IsRequired();
        idempotency.HasIndex(x => new { x.PrincipalHash, x.Operation, x.Key }).IsUnique();
        idempotency.HasIndex(x => x.ExpiresAt);
    }
}
