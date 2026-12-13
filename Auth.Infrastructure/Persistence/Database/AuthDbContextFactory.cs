using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Auth.Infrastructure.Persistence.Database;

/// <summary>Creates migration contexts from validated migration-specific environment settings.</summary>
internal sealed class AuthDbContextFactory : IDesignTimeDbContextFactory<AuthDbContext>
{
    /// <inheritdoc />
    public AuthDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("AUTH_MIGRATION_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("AUTH_MIGRATION_CONNECTION must name the migration database.");
        }

        var requireTls = Environment.GetEnvironmentVariable("AUTH_MIGRATION_REQUIRE_VERIFY_FULL");
        if (requireTls is not null && !bool.TryParse(requireTls, out _))
            throw new InvalidOperationException("AUTH_MIGRATION_REQUIRE_VERIFY_FULL must be true or false.");

        DatabaseConnectionSettings.Validate(connectionString, bool.TryParse(requireTls, out var enabled) && enabled);

        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(AuthDbContext.MigrationsHistoryTable))
            .Options;
        return new AuthDbContext(options);
    }
}
