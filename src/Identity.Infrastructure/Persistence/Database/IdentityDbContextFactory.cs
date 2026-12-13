using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Identity.Infrastructure.Persistence.Database;

/// <summary>Creates migration contexts from validated migration-specific environment settings.</summary>
internal sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    /// <inheritdoc />
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("IDENTITY_MIGRATION_CONNECTION must name the migration database.");
        }

        var requireTls = Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL");
        if (requireTls is not null && !bool.TryParse(requireTls, out _))
            throw new InvalidOperationException("IDENTITY_MIGRATION_REQUIRE_VERIFY_FULL must be true or false.");

        DatabaseConnectionSettings.Validate(connectionString, bool.TryParse(requireTls, out var enabled) && enabled);

        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable))
            .Options;
        return new IdentityDbContext(options);
    }
}
