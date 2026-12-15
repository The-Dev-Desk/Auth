using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs account deletion operations that fence the requested user and identity snapshot.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261215034000_AccountDeletionCoordination")]
public sealed class AccountDeletionCoordination : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        Procedure(migrationBuilder, """
            CREATE PROCEDURE dbo.usp_PrepareAccountDeletionForUser
                @Issuer varbinary(513), @Subject varbinary(513), @ExpectedUserId uniqueidentifier,
                @OperationId uniqueidentifier, @CorrelationId nvarchar(64)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51100, 'Account deletion requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Issuer IS NULL OR @Subject IS NULL OR @ExpectedUserId IS NULL
                        OR @ExpectedUserId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId IS NULL OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        OR @CorrelationId IS NULL OR LEN(@CorrelationId) = 0
                        THROW 51101, 'Invalid account deletion parameters.', 1;
                    DECLARE @UserId uniqueidentifier, @Status nvarchar(16), @Existing uniqueidentifier;
                    SELECT @UserId = u.Id, @Status = u.Status
                        FROM dbo.ExternalIdentities i JOIN dbo.Users u ON u.Id = i.UserId
                        WHERE i.Issuer = @Issuer AND i.Subject = @Subject;
                    IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests
                        WHERE (OperationId = @OperationId AND UserId <> @ExpectedUserId)
                           OR (UserId = @ExpectedUserId AND OperationId <> @OperationId))
                        THROW 51102, 'Account deletion operation conflicts with database state.', 1;
                    SELECT @Existing = OperationId FROM dbo.AccountDeletionRequests WHERE UserId = @ExpectedUserId;
                    IF @UserId IS NULL OR @UserId <> @ExpectedUserId
                    BEGIN
                        IF @Existing IS NOT NULL THROW 51102, 'Account deletion identity conflicts with database state.', 1;
                        COMMIT TRANSACTION;
                        SELECT 0 AS Result, CAST(NULL AS uniqueidentifier) AS UserId;
                        RETURN;
                    END;
                    IF @Existing IS NOT NULL
                    BEGIN
                        IF @Status <> N'disabled' OR EXISTS (SELECT 1 FROM dbo.Organizations WHERE OwnerUserId = @UserId)
                            THROW 51102, 'Account deletion state is inconsistent.', 1;
                        COMMIT TRANSACTION;
                        SELECT 2 AS Result, @UserId AS UserId;
                        RETURN;
                    END;
                    IF @Status <> N'active'
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 0 AS Result, CAST(NULL AS uniqueidentifier) AS UserId;
                        RETURN;
                    END;
                    IF EXISTS (SELECT 1 FROM dbo.Organizations WHERE OwnerUserId = @UserId)
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 1 AS Result, CAST(NULL AS uniqueidentifier) AS UserId;
                        RETURN;
                    END;
                    UPDATE dbo.Users SET Status = N'disabled' WHERE Id = @UserId AND Status = N'active';
                    IF @@ROWCOUNT <> 1 THROW 51102, 'Account state changed.', 1;
                    INSERT dbo.AccountDeletionRequests (OperationId, UserId) VALUES (@OperationId, @UserId);
                    INSERT dbo.AuditRecords (Id, ActorType, ActorId, SubjectUserId, Action, TargetType, TargetId, OccurredAt, CorrelationId)
                        VALUES (NEWID(), N'user', CONVERT(nvarchar(36), @UserId), @UserId, N'account.deletion_prepared',
                            N'user', CONVERT(nvarchar(36), @UserId), SYSDATETIMEOFFSET(), @CorrelationId);
                    COMMIT TRANSACTION;
                    SELECT 2 AS Result, @UserId AS UserId;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        Procedure(migrationBuilder, """
            CREATE PROCEDURE dbo.usp_CompleteAccountDeletionChecked
                @UserId uniqueidentifier, @OperationId uniqueidentifier, @CorrelationId nvarchar(64)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51100, 'Account deletion requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @UserId IS NULL OR @UserId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId IS NULL OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        OR @CorrelationId IS NULL OR LEN(@CorrelationId) = 0
                        THROW 51101, 'Invalid account deletion parameters.', 1;
                    DECLARE @Completed bit;
                    SELECT @Completed = Completed FROM dbo.AccountDeletionRequests
                        WHERE OperationId = @OperationId AND UserId = @UserId;
                    IF @Completed IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @UserId AND Status = N'disabled')
                        OR EXISTS (SELECT 1 FROM dbo.Organizations WHERE OwnerUserId = @UserId)
                        OR NOT EXISTS (SELECT 1 FROM dbo.AccountDeletionIdentityLinks WHERE OperationId = @OperationId)
                        OR EXISTS (SELECT 1 FROM dbo.AccountDeletionIdentityLinks s
                            LEFT JOIN dbo.ExternalIdentities i ON i.Id = s.ExternalIdentityId
                            WHERE s.OperationId = @OperationId AND
                                (i.Id IS NULL OR i.UserId <> @UserId OR i.Issuer <> s.Issuer OR i.Subject <> s.Subject))
                        OR EXISTS (SELECT 1 FROM dbo.ExternalIdentities i WHERE i.UserId = @UserId AND NOT EXISTS
                            (SELECT 1 FROM dbo.AccountDeletionIdentityLinks s WHERE s.OperationId = @OperationId
                                AND s.ExternalIdentityId = i.Id AND s.Issuer = i.Issuer AND s.Subject = i.Subject))
                        THROW 51102, 'Account deletion state is inconsistent.', 1;
                    IF @Completed = 1
                    BEGIN
                        IF EXISTS (SELECT 1 FROM dbo.Memberships WHERE UserId = @UserId)
                            OR NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @UserId
                                AND DisplayName COLLATE Latin1_General_100_BIN2 = N'Deleted user'
                                AND DATALENGTH(DisplayName) = DATALENGTH(N'Deleted user')
                                AND DATALENGTH(Email) = 0 AND DATALENGTH(NormalizedEmail) = 0)
                            THROW 51102, 'Account deletion state is inconsistent.', 1;
                        COMMIT TRANSACTION;
                        RETURN;
                    END;
                    DELETE dbo.Memberships WHERE UserId = @UserId;
                    UPDATE dbo.Users SET DisplayName = N'Deleted user', Email = N'', NormalizedEmail = N'' WHERE Id = @UserId;
                    UPDATE dbo.AccountDeletionRequests SET Completed = 1 WHERE OperationId = @OperationId;
                    INSERT dbo.AuditRecords (Id, ActorType, ActorId, SubjectUserId, Action, TargetType, TargetId, OccurredAt, CorrelationId)
                        VALUES (NEWID(), N'system', N'account-deletion', @UserId, N'account.deletion_completed',
                            N'user', CONVERT(nvarchar(36), @UserId), SYSDATETIMEOFFSET(), @CorrelationId);
                    COMMIT TRANSACTION;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        migrationBuilder.Sql("""
            GRANT EXECUTE ON dbo.usp_PrepareAccountDeletionForUser TO AccountDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CompleteAccountDeletionChecked TO AccountDeletionRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        EXEC dbo.usp_LockCore;
        IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests)
            THROW 51104, 'Cannot remove account deletion coordination while requests exist.', 1;
        DROP PROCEDURE dbo.usp_PrepareAccountDeletionForUser;
        DROP PROCEDURE dbo.usp_CompleteAccountDeletionChecked;
        """);

    private static void Procedure(MigrationBuilder builder, string sql) =>
        builder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
