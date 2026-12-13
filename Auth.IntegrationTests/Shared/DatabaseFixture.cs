using Auth.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Xunit;

namespace Auth.IntegrationTests.Shared;

/// <summary>Provides a migrated, disposable SQL Server database for integration tests.</summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly MsSqlContainer container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff")
        .WithDatabase("AuthSqlFoundation")
        .WithPassword($"Test-A1!{Guid.NewGuid():N}")
        .Build();

    /// <summary>Gets the connection string for the test SQL Server container.</summary>
    internal string ConnectionString => container.GetConnectionString();

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;");
        await context.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        await context.Database.ExecuteSqlRawAsync("CREATE USER auth_foundation_test WITHOUT LOGIN; ALTER ROLE CoreRuntime ADD MEMBER auth_foundation_test;");
        await context.Database.ExecuteSqlRawAsync("""
            CREATE USER auth_api_test WITHOUT LOGIN; ALTER ROLE ApiRuntime ADD MEMBER auth_api_test;
            CREATE USER auth_worker_test WITHOUT LOGIN; ALTER ROLE WorkerRuntime ADD MEMBER auth_worker_test;
            CREATE USER auth_provider_test WITHOUT LOGIN; ALTER ROLE ProviderLogRuntime ADD MEMBER auth_provider_test;
            """);
    }

    /// <summary>Creates a context configured for the test database.</summary>
    /// <returns>A new database context owned by the caller.</returns>
    internal AuthDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlServer(container.GetConnectionString(), sql => sql.MigrationsHistoryTable(AuthDbContext.MigrationsHistoryTable))
            .Options;

        return new AuthDbContext(options);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await container.DisposeAsync();
}
