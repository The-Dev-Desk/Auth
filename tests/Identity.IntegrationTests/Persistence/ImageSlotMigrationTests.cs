using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Identity.Infrastructure.Persistence.Identifiers;
using Identity.Infrastructure.Images;
using Identity.Infrastructure.Persistence.Operations;
using Identity.Infrastructure.Persistence.Organizations.Recovery;
using Identity.Application.Features.Organizations.Update;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Identity.IntegrationTests.Persistence;

/// <summary>Verifies image staging constraints and runtime access.</summary>
/// <param name="fixture">The migrated test database.</param>
[Collection(DatabaseCollection.Name)]
public sealed class ImageSlotMigrationTests(DatabaseFixture fixture)
{
    /// <summary>Requires a paired operation and bounded content for staged images.</summary>
    [Fact]
    public async Task UserSlotRejectsIncompleteAndOversizedPendingContent()
    {
        await using var db = fixture.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = Guid.NewGuid();
        var operation = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.Users (Id, Status, Email, NormalizedEmail) VALUES ({user}, N'disabled', N'', N'');
            INSERT dbo.UserImageSlots (UserId, PendingOperationId, PendingContent) VALUES ({user}, {operation}, 0x);
            """);

        var incomplete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.UserImageSlots SET PendingContent = NULL WHERE UserId = {user}"));
        Assert.Equal(547, incomplete.Number);
        var tooLarge = new byte[5_000_001];
        var oversized = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.UserImageSlots SET PendingContent = {tooLarge} WHERE UserId = {user}"));
        Assert.Equal(547, oversized.Number);
    }

    /// <summary>The API runtime can execute image operations but cannot directly access image tables.</summary>
    [Fact]
    public async Task ApiRoleCannotDirectlyModifyImageSlots()
    {
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            EXECUTE AS USER = 'identity_api_test';
            SELECT HAS_PERMS_BY_NAME(N'dbo.UserImageSlots', N'OBJECT', N'SELECT'),
                HAS_PERMS_BY_NAME(N'dbo.OrganizationImageSlots', N'OBJECT', N'UPDATE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_StageUserImage', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_StageOrganizationImage', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_CheckImageAccess', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_ReadPendingImage', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_CompleteImage', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_ListPendingImages', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_CompleteUserImagePurge', N'OBJECT', N'EXECUTE'),
                HAS_PERMS_BY_NAME(N'dbo.usp_CompleteOrganizationImagePurge', N'OBJECT', N'EXECUTE');
            REVERT;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
        for (var index = 2; index < 8; index++)
            Assert.Equal(1, reader.GetInt32(index));
        Assert.Equal(0, reader.GetInt32(8));
        Assert.Equal(0, reader.GetInt32(9));
    }

    /// <summary>Stages only authorized images and makes retries idempotent while blocking competing operations.</summary>
    [Fact]
    public async Task StagingIsAuthorizedAndDurable()
    {
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"IdentityImageSlots_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlServer(connection.ConnectionString, sql => sql.MigrationsHistoryTable(IdentityDbContext.MigrationsHistoryTable))
            .Options;
        await using var db = new IdentityDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE USER image_org_purge_test WITHOUT LOGIN;
                ALTER ROLE OrganizationDeletionRuntime ADD MEMBER image_org_purge_test;
                CREATE USER image_user_purge_test WITHOUT LOGIN;
                ALTER ROLE AccountDeletionRuntime ADD MEMBER image_user_purge_test;
                """);
            foreach (var (impersonation, kind) in new[]
            {
                ("EXECUTE AS USER = 'image_org_purge_test'", ImageOwnerKind.Organization),
                ("EXECUTE AS USER = 'image_user_purge_test'", ImageOwnerKind.User)
            })
            {
                await using var restricted = new IdentityDbContext(options);
                await restricted.Database.OpenConnectionAsync();
                await restricted.Database.ExecuteSqlRawAsync(impersonation);
                try
                {
                    var imageStore = new SqlImagePurgeStore(restricted, kind);
                    var missingOwner = Guid.NewGuid();
                    var missingOperation = Guid.NewGuid();
                    Assert.False(await imageStore.IsReservedAsync(missingOwner, missingOperation, CancellationToken.None));
                    var unavailable = await Assert.ThrowsAsync<SqlException>(() =>
                        imageStore.CompleteAsync(missingOwner, missingOperation, CancellationToken.None));
                    Assert.Equal(51306, unavailable.Number);
                    if (kind == ImageOwnerKind.User)
                    {
                        var missingRequest = await Assert.ThrowsAsync<SqlException>(() =>
                            imageStore.HasUserSlotAsync(missingOwner, missingOperation, CancellationToken.None));
                        Assert.Equal(51306, missingRequest.Number);
                    }
                    var denied = await Assert.ThrowsAsync<SqlException>(() =>
                        restricted.Database.ExecuteSqlRawAsync("SELECT * FROM dbo.UserImageSlots"));
                    Assert.Equal(229, denied.Number);
                }
                finally
                {
                    await restricted.Database.ExecuteSqlRawAsync("REVERT");
                    await restricted.Database.CloseConnectionAsync();
                }
            }
            var user = Guid.NewGuid();
            const string issuer = "https://issuer.example.invalid/";
            const string subject = "image-test";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CreateStandaloneUser @UserId={user}, @Email={"image@example.invalid"}, @NormalizedEmail={"IMAGE@EXAMPLE.INVALID"}");
            db.ExternalIdentities.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = user, Issuer = issuer, Subject = subject });
            await db.SaveChangesAsync();
            await db.Database.OpenConnectionAsync();

            var operation = Guid.NewGuid();
            var mutations = new SqlImageMutationStore(db);
            var access = new SqlImageAccessStore(db);
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Inaccessible),
                await access.CheckAsync(issuer, "unknown", ImageOwnerKind.User, null, CancellationToken.None));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Absent, user),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.User, null, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => mutations.StageUserAsync(
                new string('x', 513), subject, operation, [1], "image-test", CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentException>(() => mutations.StageUserAsync(
                issuer, subject, operation, [1], new string('x', 65), CancellationToken.None));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Inaccessible),
                await mutations.StageUserAsync(issuer, "unknown", operation, [1], "image-test", CancellationToken.None));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Staged, user),
                await mutations.StageUserAsync(issuer, subject, operation, [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Pending, user),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.User, null, CancellationToken.None));
            Assert.Equal(2, await StageAsync(subject, operation, [1, 2]));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Busy),
                await mutations.StageUserAsync(issuer, subject, Guid.NewGuid(), [3], "image-test", CancellationToken.None));
            var conflict = await Assert.ThrowsAsync<SqlException>(() => StageAsync(subject, operation, [1, 2, 0]));
            Assert.Equal(51302, conflict.Number);
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.Action == "user.photo_updated"));
            Assert.Equal(new byte[] { 1, 2 }, await ReadPendingAsync(0, user, operation));
            Assert.Null(await ReadPendingAsync(0, user, Guid.NewGuid()));
            Assert.False(await CompleteAsync(0, user, Guid.NewGuid()));
            Assert.True(await CompleteAsync(0, user, operation));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Available, user),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.User, null, CancellationToken.None));
            Assert.Null(await ReadPendingAsync(0, user, operation));
            Assert.True(await HasUserImageAsync());
            var removal = Guid.NewGuid();
            Assert.Equal(2, await StageAsync(subject, removal, []));
            Assert.Empty((await ReadPendingAsync(0, user, removal))!);
            Assert.True(await CompleteAsync(0, user, removal));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Absent, user),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.User, null, CancellationToken.None));
            Assert.False(await HasUserImageAsync());
            var pendingUser = Guid.NewGuid();
            Assert.Equal(2, await StageAsync(subject, pendingUser, [4]));
            foreach (var procedure in new[] { "dbo.usp_CompleteAccountDeletion", "dbo.usp_CompleteAccountDeletionChecked" })
            {
                var deletion = await Assert.ThrowsAsync<SqlException>(() => CompleteAccountDeletionAsync(procedure));
                Assert.Equal(51303, deletion.Number);
            }

            var organization = Guid.NewGuid();
            var member = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC dbo.usp_CreateOrganization @UserId={user}, @OrganizationId={organization},
                    @OrganizationName={"Test organization"}, @MembershipId={Guid.NewGuid()};
                EXEC dbo.usp_CreateUserAndMembership @UserId={member}, @Email={"member@example.invalid"},
                    @NormalizedEmail={"MEMBER@EXAMPLE.INVALID"}, @OrganizationId={organization},
                    @MembershipId={Guid.NewGuid()}, @RoleCode={"Member"};
                """);
            db.ExternalIdentities.Add(new ExternalIdentity { Id = Guid.NewGuid(), UserId = member, Issuer = issuer, Subject = "member" });
            await db.SaveChangesAsync();
            var version = await db.Organizations.Where(x => x.Id == organization).Select(x => x.Version).SingleAsync();
            var logoOperation = Guid.NewGuid();
            Assert.Equal(new ImageStageResult(ImageStageStatus.Inaccessible),
                await mutations.StageOrganizationAsync(issuer, "unknown", organization, version, logoOperation, [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(0, await StageOrganizationAsync(subject, Guid.NewGuid(), version, logoOperation));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Forbidden),
                await mutations.StageOrganizationAsync(issuer, "member", organization, version, logoOperation, [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(new ImageStageResult(ImageStageStatus.PreconditionFailed),
                await mutations.StageOrganizationAsync(issuer, subject, organization, version + 1, logoOperation, [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Staged, organization, version + 1),
                await mutations.StageOrganizationAsync(issuer, subject, organization, version, logoOperation, [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Pending, organization),
                await access.CheckAsync(issuer, "member", ImageOwnerKind.Organization, organization, CancellationToken.None));
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Inaccessible),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.Organization, Guid.NewGuid(), CancellationToken.None));
            Assert.Equal(4, await StageOrganizationAsync(subject, organization, version, logoOperation));
            Assert.Equal(new ImageStageResult(ImageStageStatus.Busy),
                await mutations.StageOrganizationAsync(issuer, subject, organization, version + 1, Guid.NewGuid(), [1, 2], "image-test", CancellationToken.None));
            Assert.Equal(version + 1, await db.Organizations.Where(x => x.Id == organization).Select(x => x.Version).SingleAsync());
            Assert.Equal(1, await db.AuditRecords.CountAsync(x => x.Action == "organization.logo_updated"));
            var pendingStore = new SqlImagePendingStore(db);
            var firstPage = await pendingStore.ListAsync(null, 1, CancellationToken.None);
            Assert.Equal(new ImageOperation(ImageOwnerKind.User, user, pendingUser), Assert.Single(firstPage));
            var secondPage = await pendingStore.ListAsync(firstPage[0], 1, CancellationToken.None);
            Assert.Equal(new ImageOperation(ImageOwnerKind.Organization, organization, logoOperation), Assert.Single(secondPage));
            Assert.Empty(await pendingStore.ListAsync(secondPage[0], 1, CancellationToken.None));
            Assert.Equal(new byte[] { 1, 2 }, await ReadPendingAsync(1, organization, logoOperation));
            var rollback = await Assert.ThrowsAsync<SqlException>(() =>
                db.GetService<IMigrator>().MigrateAsync("20261218235400_RestrictMemberDirectory"));
            Assert.Equal(51305, rollback.Number);

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                EXEC dbo.usp_UpdateOrganization @OrganizationId={organization}, @ExpectedVersion={version + 1},
                    @Name={"Test organization"}, @Archive={true}, @Description={null}, @UpdateDescription={false};
                UPDATE dbo.Organizations SET ArchivedAt = DATEADD(day, -31, SYSUTCDATETIME()) WHERE Id = {organization};
                """);
            Assert.Equal(new ImageAccessResult(ImageAccessStatus.Inaccessible),
                await access.CheckAsync(issuer, subject, ImageOwnerKind.Organization, organization, CancellationToken.None));
            var archivedVersion = version + 2;
            var purge = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            Assert.Equal(0, await ReservePurgeAsync(purge, archivedVersion + 1, now));
            Assert.Equal(1, await ReservePurgeAsync(purge, archivedVersion, now));
            Assert.Equal(1, await ReservePurgeAsync(purge, archivedVersion, now));
            var competingPurge = await Assert.ThrowsAsync<SqlException>(() => ReservePurgeAsync(Guid.NewGuid(), archivedVersion, now));
            Assert.Equal(51306, competingPurge.Number);
            var journalPath = Path.Combine(Path.GetTempPath(), $"identity-image-journal-{Guid.NewGuid():N}");
            try
            {
                var journal = new LocalDeletionJournal(journalPath);
                journal.Initialize();
                var guard = new DevelopmentDeletionRecoveryGuard(db, db, journalPath);
                await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureSafeAsync(CancellationToken.None));
                journal.Begin(purge, "organization", organization);
                await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureSafeAsync(CancellationToken.None));
                journal.Commit(purge, "organization", organization);
                await Assert.ThrowsAsync<InvalidOperationException>(() => guard.EnsureSafeAsync(CancellationToken.None));
            }
            finally
            {
                File.Delete(journalPath);
                File.Delete(journalPath + ".lock");
            }
            Assert.Null(await ReadPendingAsync(1, organization, logoOperation));
            Assert.Empty(await pendingStore.ListAsync(firstPage[0], 1, CancellationToken.None));
            var restore = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RestoreOrganization @OrganizationId={organization}, @OwnerUserId={user}, @ExpectedVersion={archivedVersion}"));
            Assert.Equal(51306, restore.Number);
            var recovery = new OrganizationRecoveryStore(db, TimeProvider.System);
            var restoreResult = await recovery.RestoreAsync(issuer, subject, organization, archivedVersion, "image-test", CancellationToken.None);
            Assert.Equal(OrganizationUpdateStatus.PurgeInProgress, restoreResult.Status);
            var prematurePurge = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_DeleteArchivedOrganization @OrganizationId={organization}, @ExpectedVersion={archivedVersion}, @Now={now}, @OperationId={purge}"));
            Assert.Equal(547, prematurePurge.Number);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_CompleteOrganizationImagePurge @OrganizationId={organization}, @OperationId={purge}");
            var mismatchedPurge = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_DeleteArchivedOrganization @OrganizationId={organization}, @ExpectedVersion={archivedVersion}, @Now={now}, @OperationId={Guid.NewGuid()}"));
            Assert.Equal(51306, mismatchedPurge.Number);
            var restoreAfterCleanup = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RestoreOrganization @OrganizationId={organization}, @OwnerUserId={user}, @ExpectedVersion={archivedVersion}"));
            Assert.Equal(51306, restoreAfterCleanup.Number);
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE dbo.UserImageSlots WHERE UserId = {user}");
            var rollbackWithIntent = await Assert.ThrowsAsync<SqlException>(() =>
                db.GetService<IMigrator>().MigrateAsync("20261218235400_RestrictMemberDirectory"));
            Assert.Equal(51305, rollbackWithIntent.Number);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_DeleteArchivedOrganization @OrganizationId={organization}, @ExpectedVersion={archivedVersion}, @Now={now}, @OperationId={purge}");

            async Task<int> ReservePurgeAsync(Guid id, long expectedVersion, DateTimeOffset at)
            {
                await using var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "dbo.usp_ReserveOrganizationImagePurge";
                command.Parameters.Add("@OrganizationId", SqlDbType.UniqueIdentifier).Value = organization;
                command.Parameters.Add("@ExpectedVersion", SqlDbType.BigInt).Value = expectedVersion;
                command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = id;
                command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = at;
                return (int)(await command.ExecuteScalarAsync())!;
            }

            async Task<int> StageAsync(string callerSubject, Guid id, byte[] content)
            {
                await using var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "dbo.usp_StageUserImage";
                command.Parameters.Add("@Issuer", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(issuer);
                command.Parameters.Add("@Subject", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(callerSubject);
                command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = id;
                command.Parameters.Add("@Content", SqlDbType.VarBinary, -1).Value = content;
                command.Parameters.Add("@CorrelationId", SqlDbType.NVarChar, 64).Value = "image-test";
                return (int)(await command.ExecuteScalarAsync())!;
            }

            async Task<int> StageOrganizationAsync(string callerSubject, Guid org, long expectedVersion, Guid id)
            {
                await using var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = "dbo.usp_StageOrganizationImage";
                command.Parameters.Add("@Issuer", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(issuer);
                command.Parameters.Add("@Subject", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(callerSubject);
                command.Parameters.Add("@OrganizationId", SqlDbType.UniqueIdentifier).Value = org;
                command.Parameters.Add("@ExpectedVersion", SqlDbType.BigInt).Value = expectedVersion;
                command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = id;
                command.Parameters.Add("@Content", SqlDbType.VarBinary, -1).Value = new byte[] { 1, 2 };
                command.Parameters.Add("@CorrelationId", SqlDbType.NVarChar, 64).Value = "image-test";
                return (int)(await command.ExecuteScalarAsync())!;
            }

            async Task<byte[]?> ReadPendingAsync(byte kind, Guid owner, Guid id)
            {
                await using var command = RecoveryCommand("dbo.usp_ReadPendingImage", kind, owner, id);
                var result = await command.ExecuteScalarAsync();
                return result is DBNull ? null : (byte[])result!;
            }

            async Task<bool> CompleteAsync(byte kind, Guid owner, Guid id)
            {
                await using var command = RecoveryCommand("dbo.usp_CompleteImage", kind, owner, id);
                return (bool)(await command.ExecuteScalarAsync())!;
            }

            async Task<bool> HasUserImageAsync()
            {
                await using var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandText = "SELECT HasImage FROM dbo.UserImageSlots WHERE UserId = @UserId";
                command.Parameters.Add("@UserId", SqlDbType.UniqueIdentifier).Value = user;
                return (bool)(await command.ExecuteScalarAsync())!;
            }

            SqlCommand RecoveryCommand(string procedure, byte kind, Guid owner, Guid id)
            {
                var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = procedure;
                command.Parameters.Add("@Kind", SqlDbType.TinyInt).Value = kind;
                command.Parameters.Add("@OwnerId", SqlDbType.UniqueIdentifier).Value = owner;
                command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = id;
                return command;
            }

            async Task CompleteAccountDeletionAsync(string procedure)
            {
                await using var command = (SqlCommand)db.Database.GetDbConnection().CreateCommand();
                command.CommandType = CommandType.StoredProcedure;
                command.CommandText = procedure;
                command.Parameters.Add("@UserId", SqlDbType.UniqueIdentifier).Value = user;
                command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
                command.Parameters.Add("@CorrelationId", SqlDbType.NVarChar, 64).Value = "image-test";
                await command.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
