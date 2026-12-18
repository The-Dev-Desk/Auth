using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Xunit;

namespace Identity.IntegrationTests.Shared;

/// <summary>Provides a migrated, disposable SQL Server database for integration tests.</summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    /// <summary>The pinned SQL Server image used by integration tests.</summary>
    internal const string SqlServerImage = "mcr.microsoft.com/mssql/server:2022-latest@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff";

    private readonly MsSqlContainer container = new MsSqlBuilder(SqlServerImage)
        .WithDatabase("IdentitySqlFoundation")
        .WithPassword($"Test-A1!{Guid.NewGuid():N}")
        .Build();

    /// <summary>Gets the connection string for the test SQL Server container.</summary>
    internal string ConnectionString => container.GetConnectionString();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await container.StartAsync();
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;");
        await context.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        await context.Database.ExecuteSqlRawAsync("CREATE USER identity_foundation_test WITHOUT LOGIN; ALTER ROLE CoreRuntime ADD MEMBER identity_foundation_test;");
        await context.Database.ExecuteSqlRawAsync("""
            CREATE USER identity_api_test WITHOUT LOGIN; ALTER ROLE ApiRuntime ADD MEMBER identity_api_test;
            CREATE USER identity_worker_test WITHOUT LOGIN; ALTER ROLE WorkerRuntime ADD MEMBER identity_worker_test;
            CREATE USER identity_provider_test WITHOUT LOGIN; ALTER ROLE ProviderLogRuntime ADD MEMBER identity_provider_test;
            """);
    }

    /// <summary>Creates a context configured for the test database.</summary>
    /// <returns>A new database context owned by the caller.</returns>
    internal IdentityDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(container.GetConnectionString(), sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable))
            .Options;

        return new IdentityDbContext(options);
    }

    /// <inheritdoc />
    public async Task DisposeAsync() => await container.DisposeAsync();
}
