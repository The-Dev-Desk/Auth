using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures encrypted setup-ticket tracking.</summary>
internal sealed class OrganizationSsoTicketConfiguration : IEntityTypeConfiguration<OrganizationSsoTicket>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OrganizationSsoTicket> tickets)
    {
        tickets.ToTable("OrganizationSsoTickets", table =>
        {
            table.HasCheckConstraint("CK_OrganizationSsoTickets_Nonce", "DATALENGTH([Nonce]) = 12");
            table.HasCheckConstraint("CK_OrganizationSsoTickets_Ciphertext", "DATALENGTH([Ciphertext]) BETWEEN 1 AND 2048");
            table.HasCheckConstraint("CK_OrganizationSsoTickets_Tag", "DATALENGTH([Tag]) = 16");
            table.HasCheckConstraint("CK_OrganizationSsoTickets_KeyVersion", "LTRIM(RTRIM([KeyVersion])) <> N''");
        });
        tickets.HasKey(x => x.Id);
        tickets.Property(x => x.Id).ValueGeneratedNever();
        tickets.Property(x => x.ProfileId).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2").IsRequired();
        tickets.Property(x => x.KeyVersion).HasMaxLength(64).IsRequired();
        tickets.Property(x => x.Nonce).HasColumnType("varbinary(12)").IsRequired();
        tickets.Property(x => x.Ciphertext).HasColumnType("varbinary(2048)").IsRequired();
        tickets.Property(x => x.Tag).HasColumnType("varbinary(16)").IsRequired();
        tickets.HasIndex(x => new { x.OrganizationId, x.ActorUserId });
        // Keep revocation material even if its organization or actor is removed.
    }
}
