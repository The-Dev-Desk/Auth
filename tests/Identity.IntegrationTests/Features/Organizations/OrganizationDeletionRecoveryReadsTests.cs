using Identity.Infrastructure.Persistence.Auditing;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Organizations.Deletion;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Identity.IntegrationTests.Features.Organizations;

/// <summary>Exercises separately authorized organization recovery reads against disposable SQL Server.</summary>
/// <param name="fixture">The SQL Server fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class OrganizationDeletionRecoveryReadsTests(DatabaseFixture fixture)
{
    /// <summary>Upgrades existing markers and verifies that the recovery role cannot delete or mutate data.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RestrictedRecoveryRoleCanOnlyListAndVerify()
    {
        await using var database = await IsolatedDatabase.CreateAsync(fixture, "20261215034000_AccountDeletionCoordination");
        var db = database.Context;
        var (organization, owner, operation, auditId) = await SeedAndDeleteAsync(db, legacy: true);
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.database_role_members
            WHERE role_principal_id = DATABASE_PRINCIPAL_ID(N'OrganizationDeletionRecoveryRuntime')
            """).SingleAsync());

        await db.Database.ExecuteSqlRawAsync("""
            CREATE USER org_read_only_test WITHOUT LOGIN;
            ALTER ROLE OrganizationDeletionRecoveryRuntime ADD MEMBER org_read_only_test;
            CREATE USER org_delete_test WITHOUT LOGIN;
            ALTER ROLE OrganizationDeletionRuntime ADD MEMBER org_delete_test;
            """);
        await using var readerDb = database.CreateContext();
        await readerDb.Database.OpenConnectionAsync();
        try
        {
            await readerDb.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'org_read_only_test'");
            var store = new OrganizationDeletionStore(readerDb, TimeProvider.System);
            Assert.Contains(await store.ListMarkersAsync(CancellationToken.None),
                item => item.OperationId == operation && item.OrganizationId == organization);
            Assert.Empty(await store.ListImagePurgeIntentsAsync(CancellationToken.None));
            Assert.Equal(OrganizationDeletionVerification.Applied,
                await store.VerifyAsync(organization, operation, CancellationToken.None));
            Assert.Equal(OrganizationDeletionVerification.NotRecorded,
                await store.VerifyAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None));
            Assert.Equal(OrganizationDeletionVerification.Conflict,
                await store.VerifyAsync(organization, Guid.NewGuid(), CancellationToken.None));
            Assert.Equal(OrganizationDeletionVerification.Conflict,
                await store.VerifyAsync(Guid.NewGuid(), operation, CancellationToken.None));

            string[] prohibited =
            [
                "SELECT * FROM dbo.OrganizationDeletionMarkers",
                "SELECT * FROM dbo.OrganizationImagePurgeIntents",
                "EXEC dbo.usp_CompleteOrganizationImagePurge @OrganizationId='00000000-0000-0000-0000-000000000001', @OperationId='00000000-0000-0000-0000-000000000002'",
                "DELETE FROM dbo.OrganizationDeletionMarkers",
                "INSERT dbo.OrganizationDeletionMarkers (OperationId, OrganizationId) VALUES (NEWID(), NEWID())",
                "UPDATE dbo.Organizations SET Name = N'changed'",
                "DELETE FROM dbo.AuditRecords",
                "EXEC dbo.usp_LockCore",
                "EXEC dbo.usp_ListOrganizationDeletionCandidates @Now='2026-01-01T00:00:00+00:00', @Limit=1",
                """
                EXEC dbo.usp_DeleteArchivedOrganization @OrganizationId='00000000-0000-0000-0000-000000000001',
                    @ExpectedVersion=1, @Now='2026-01-01T00:00:00+00:00',
                    @OperationId='00000000-0000-0000-0000-000000000002', @Verify=0
                """,
                """
                EXEC dbo.usp_DeleteArchivedOrganization @OrganizationId='00000000-0000-0000-0000-000000000001',
                    @ExpectedVersion=1, @Now='2026-01-01T00:00:00+00:00',
                    @OperationId='00000000-0000-0000-0000-000000000002', @Verify=1
                """
            ];
            foreach (var sql in prohibited)
            {
                var error = await Assert.ThrowsAsync<SqlException>(() => readerDb.Database.ExecuteSqlRawAsync(sql));
                Assert.Equal(229, error.Number);
            }

            await db.Database.ExecuteSqlRawAsync("DISABLE TRIGGER dbo.TR_Organizations_AuditKey ON dbo.Organizations");
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.Organizations (Id, Name, Status, OwnerUserId)
                    VALUES ({organization}, {"Restored"}, {"archived"}, {owner})
                    """);
            }
            finally { await db.Database.ExecuteSqlRawAsync("ENABLE TRIGGER dbo.TR_Organizations_AuditKey ON dbo.Organizations"); }
            Assert.Equal(OrganizationDeletionVerification.Conflict,
                await store.VerifyAsync(organization, operation, CancellationToken.None));
        }
        finally
        {
            await readerDb.Database.ExecuteSqlRawAsync("REVERT");
            await readerDb.Database.CloseConnectionAsync();
        }

        await readerDb.Database.OpenConnectionAsync();
        try
        {
            await readerDb.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'org_delete_test'");
            await readerDb.Database.ExecuteSqlRawAsync(
                "EXEC dbo.usp_ListOrganizationDeletionCandidates @Now='2026-01-01T00:00:00+00:00', @Limit=1");
            var store = new OrganizationDeletionStore(readerDb, TimeProvider.System);
            Assert.Contains(await store.ListMarkersAsync(CancellationToken.None), item => item.OperationId == operation);
            Assert.Empty(await store.ListImagePurgeIntentsAsync(CancellationToken.None));
            Assert.Equal(OrganizationDeletionVerification.Conflict,
                await store.VerifyAsync(organization, operation, CancellationToken.None));
            var error = await Assert.ThrowsAsync<SqlException>(() =>
                readerDb.Database.ExecuteSqlRawAsync("SELECT * FROM dbo.OrganizationDeletionMarkers"));
            Assert.Equal(229, error.Number);
        }
        finally
        {
            await readerDb.Database.ExecuteSqlRawAsync("REVERT");
            await readerDb.Database.CloseConnectionAsync();
        }

        Assert.True(await db.AuditRecords.AnyAsync(x => x.Id == auditId && x.OrganizationId == organization));
        Assert.True(await db.Set<OrganizationDeletionMarker>().AnyAsync(x => x.OperationId == operation));
    }

    /// <summary>Downgrades and re-upgrades the read-only migration without losing existing marker evidence.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task MigrationDowngradeAndUpgradePreserveMarkers()
    {
        await using var database = await IsolatedDatabase.CreateAsync(fixture, "20261215040000_OrganizationDeletionCandidates");
        var db = database.Context;
        var (organization, _, operation, auditId) = await SeedAndDeleteAsync(db, legacy: true);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261215034000_AccountDeletionCoordination");
        Assert.True(await db.Set<OrganizationDeletionMarker>().AnyAsync(x => x.OperationId == operation));
        Assert.True(await db.AuditRecords.AnyAsync(x => x.Id == auditId));
        await migrator.MigrateAsync("20261215040000_OrganizationDeletionCandidates");
        var store = new OrganizationDeletionStore(db, TimeProvider.System);
        Assert.Equal(OrganizationDeletionVerification.Applied,
            await store.VerifyAsync(organization, operation, CancellationToken.None));
    }

    private static async Task<(Guid Organization, Guid Owner, Guid Operation, Guid AuditId)> SeedAndDeleteAsync(IdentityDbContext db, bool legacy = false)
    {
        var organization = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var operation = Guid.NewGuid();
        if (legacy)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC dbo.usp_CreateUserAndOrganization @UserId={owner}, @DisplayName={"Owner"}, @Email={$"{owner:N}@example.invalid"},
                    @NormalizedEmail={$"{owner:N}@example.invalid".ToUpperInvariant()}, @OrganizationId={organization}, @OrganizationName={"Organization"},
                    @MembershipId={Guid.NewGuid()};
                """);
        else await db.Database.ExecuteSqlInterpolatedAsync($"""
            EXEC dbo.usp_CreateUserAndOrganization @UserId={owner}, @Email={$"{owner:N}@example.invalid"},
                @NormalizedEmail={$"{owner:N}@example.invalid".ToUpperInvariant()}, @OrganizationId={organization}, @OrganizationName={"Organization"},
                @MembershipId={Guid.NewGuid()};
            """);
        var audit = AuditRecords.ForUser(organization, owner, "test.history", "organization", organization,
            DateTimeOffset.UtcNow, "test");
        db.AuditRecords.Add(audit);
        await db.SaveChangesAsync();
        var archived = DateTimeOffset.UtcNow.AddDays(-31);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Organizations SET Status = N'archived', ArchivedAt = {archived}, Version = 1 WHERE Id = {organization}");
        Assert.True(await new OrganizationDeletionStore(db, TimeProvider.System).DeleteAsync(organization, 1, operation, CancellationToken.None));
        return (organization, owner, operation, audit.Id);
    }

    private sealed class IsolatedDatabase(IdentityDbContext context, string connectionString) : IAsyncDisposable
    {
        public IdentityDbContext Context { get; } = context;

        public static async Task<IsolatedDatabase> CreateAsync(DatabaseFixture fixture, string? migration = null)
        {
            var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
            {
                InitialCatalog = $"IdentityOrganizationRecovery_{Guid.NewGuid():N}"
            };
            var context = CreateContext(connection.ConnectionString);
            try
            {
                await context.GetService<IMigrator>().MigrateAsync(migration);
                return new IsolatedDatabase(context, connection.ConnectionString);
            }
            catch
            {
                await context.Database.EnsureDeletedAsync();
                await context.DisposeAsync();
                throw;
            }
        }

        public IdentityDbContext CreateContext() => CreateContext(connectionString);

        private static IdentityDbContext CreateContext(string connection) => new(
            new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer(connection, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable)).Options);

        public async ValueTask DisposeAsync()
        {
            try { await Context.Database.EnsureDeletedAsync(); }
            finally { await Context.DisposeAsync(); }
        }
    }
}
