using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures invitation status invariants, token hashes, tenant keys, and pending-email uniqueness.</summary>
internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Invitation> invitations)
    {
        invitations.ToTable("Invitations", table =>
        {
            table.HasCheckConstraint("CK_Invitations_Status", "[Status] IN (N'pending', N'accepted', N'revoked', N'expired') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
            table.HasCheckConstraint("CK_Invitations_TokenHash", "DATALENGTH([TokenHash]) = 32");
            table.HasCheckConstraint("CK_Invitations_NormalizedEmail", "DATALENGTH([NormalizedEmail]) BETWEEN 2 AND 1281 AND SUBSTRING([NormalizedEmail], DATALENGTH([NormalizedEmail]), 1) = 0x01");
            table.HasCheckConstraint("CK_Invitations_Role", "[RoleCode] <> N'Owner' AND DATALENGTH([RoleCode]) = DATALENGTH(RTRIM([RoleCode]))");
            table.HasCheckConstraint("CK_Invitations_Acceptance", "([Status] = N'accepted' AND [AcceptedByUserId] IS NOT NULL) OR ([Status] <> N'accepted' AND [AcceptedByUserId] IS NULL)");
        });
        invitations.HasKey(x => x.Id);
        invitations.HasAlternateKey(x => new { x.OrganizationId, x.Id });
        invitations.Property(x => x.Id).ValueGeneratedNever();
        invitations.Property(x => x.Email).HasMaxLength(320).IsRequired();
        invitations.Property(x => x.NormalizedEmail).HasConversion(OrdinalString.Converter).HasColumnType("varbinary(1281)").IsRequired();
        invitations.Property(x => x.RoleCode).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2").IsRequired();
        invitations.Property(x => x.TokenHash).HasColumnType("varbinary(32)").IsRequired();
        invitations.Property(x => x.Status).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").IsRequired();
        invitations.Property(x => x.Version).HasDefaultValue(0L).IsConcurrencyToken();
        invitations.HasIndex(x => new { x.OrganizationId, x.NormalizedEmail }).IsUnique().HasFilter("[Status] = N'pending'");
        invitations.HasIndex(x => new { x.ExpiresAt, x.OrganizationId }).HasFilter("[Status] = N'pending'");
        invitations.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        invitations.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleCode).HasPrincipalKey(x => x.Code).OnDelete(DeleteBehavior.Restrict);
        invitations.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
        invitations.HasOne<User>().WithMany().HasForeignKey(x => x.AcceptedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
