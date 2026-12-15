using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs unassigned, development-only account deletion operations.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261215032000_AccountDeletionStorage")]
public sealed class AccountDeletionStorage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE dbo.AccountDeletionRequests (
                OperationId uniqueidentifier NOT NULL CONSTRAINT PK_AccountDeletionRequests PRIMARY KEY,
                UserId uniqueidentifier NOT NULL,
                Completed bit NOT NULL CONSTRAINT DF_AccountDeletionRequests_Completed DEFAULT 0,
                CONSTRAINT AK_AccountDeletionRequests_UserId UNIQUE (UserId),
                CONSTRAINT FK_AccountDeletionRequests_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users(Id)
            );
            CREATE ROLE AccountDeletionRuntime AUTHORIZATION dbo;
            """);

        Procedure(migrationBuilder, """
            CREATE PROCEDURE dbo.usp_PrepareAccountDeletion
                @Issuer varbinary(513), @Subject varbinary(513), @OperationId uniqueidentifier,
                @CorrelationId nvarchar(64)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51100, 'Account deletion requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Issuer IS NULL OR @Subject IS NULL OR @OperationId IS NULL
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        OR @CorrelationId IS NULL OR LEN(@CorrelationId) = 0
                        THROW 51101, 'Invalid account deletion parameters.', 1;
                    DECLARE @UserId uniqueidentifier, @Status nvarchar(16), @Existing uniqueidentifier;
                    SELECT @UserId = u.Id, @Status = u.Status
                        FROM dbo.ExternalIdentities i JOIN dbo.Users u ON u.Id = i.UserId
                        WHERE i.Issuer = @Issuer AND i.Subject = @Subject;
                    IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests
                        WHERE OperationId = @OperationId AND (UserId <> @UserId OR @UserId IS NULL))
                        THROW 51102, 'Account deletion operation conflicts with another user.', 1;
                    SELECT @Existing = OperationId FROM dbo.AccountDeletionRequests WHERE UserId = @UserId;
                    IF @Existing IS NOT NULL
                    BEGIN
                        IF @Existing <> @OperationId THROW 51102, 'Account already has a different deletion operation.', 1;
                        IF @Status <> N'disabled' THROW 51102, 'Account deletion state is inconsistent.', 1;
                        COMMIT TRANSACTION;
                        SELECT 2 AS Result, @UserId AS UserId;
                        RETURN;
                    END;
                    IF @UserId IS NULL OR @Status <> N'active'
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
            CREATE PROCEDURE dbo.usp_CompleteAccountDeletion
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
                        THROW 51102, 'Account deletion request is unavailable or inconsistent.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.Organizations WHERE OwnerUserId = @UserId)
                        THROW 51103, 'An organization owner cannot be deleted.', 1;
                    IF @Completed = 1
                    BEGIN
                        IF EXISTS (SELECT 1 FROM dbo.Memberships WHERE UserId = @UserId)
                            OR NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @UserId AND DisplayName = N'Deleted user'
                                AND Email = N'' AND NormalizedEmail = N'')
                            THROW 51102, 'Completed account deletion state is inconsistent.', 1;
                        COMMIT TRANSACTION;
                        RETURN;
                    END;
                    DELETE dbo.Memberships WHERE UserId = @UserId;
                    UPDATE dbo.Users SET DisplayName = N'Deleted user', Email = N'', NormalizedEmail = N''
                        WHERE Id = @UserId;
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
            GRANT EXECUTE ON dbo.usp_PrepareAccountDeletion TO AccountDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CompleteAccountDeletion TO AccountDeletionRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC dbo.usp_LockCore;
            IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests)
                THROW 51104, 'Cannot downgrade while account deletion requests exist.', 1;
            DROP PROCEDURE dbo.usp_PrepareAccountDeletion;
            DROP PROCEDURE dbo.usp_CompleteAccountDeletion;
            DROP ROLE AccountDeletionRuntime;
            DROP TABLE dbo.AccountDeletionRequests;
            """);
    }

    private static void Procedure(MigrationBuilder builder, string sql) =>
        builder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
