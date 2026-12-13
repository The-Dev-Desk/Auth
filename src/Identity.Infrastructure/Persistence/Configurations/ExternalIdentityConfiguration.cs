using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures ordinal provider identity keys and their unique user links.</summary>
internal sealed class ExternalIdentityConfiguration : IEntityTypeConfiguration<ExternalIdentity>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ExternalIdentity> identities)
    {
        identities.ToTable("ExternalIdentities", table =>
        {
            table.HasCheckConstraint("CK_ExternalIdentities_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
            table.HasCheckConstraint("CK_ExternalIdentities_Subject", "DATALENGTH([Subject]) BETWEEN 2 AND 513 AND SUBSTRING([Subject], DATALENGTH([Subject]), 1) = 0x01");
        });
        identities.HasKey(x => x.Id);
        identities.Property(x => x.Id).ValueGeneratedNever();
        identities.Property(x => x.Issuer).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(513)").IsRequired();
        identities.Property(x => x.Subject).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(513)").IsRequired();
        identities.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
        identities.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
