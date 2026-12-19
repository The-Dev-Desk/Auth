using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Identity.Infrastructure.Persistence.Configurations;

/// <summary>Configures user status constraints, profile lengths, email lookup, and invariant revisions.</summary>
internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<User> users)
    {
        users.ToTable("Users", table => table.HasCheckConstraint("CK_Users_Status",
            "[Status] IN (N'active', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))"));
        users.HasKey(x => x.Id);
        users.Property(x => x.Id).ValueGeneratedNever();
        users.Property(x => x.Status).HasMaxLength(16).UseCollation("Latin1_General_100_BIN2").IsRequired();
        users.Property(x => x.Email).HasMaxLength(320).IsRequired();
        users.Property(x => x.DisplayName).HasMaxLength(320);
        users.Property(x => x.NormalizedEmail).HasMaxLength(320).UseCollation("Latin1_General_100_BIN2").IsRequired();
        users.HasIndex(x => x.NormalizedEmail).IsUnique().HasFilter("[NormalizedEmail] <> N''");
        users.Property(x => x.InvariantRevision).HasDefaultValue(0L);
    }
}
