using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs separately authorized, read-only account deletion recovery operations.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261215033000_AccountDeletionRecoveryReads")]
public sealed class AccountDeletionRecoveryReads : Migration
{
    private const string InvalidState = """
        u.Id IS NULL OR u.Status <> N'disabled'
        OR NOT EXISTS (SELECT 1 FROM dbo.AccountDeletionIdentityLinks s WHERE s.OperationId = r.OperationId)
        OR EXISTS (SELECT 1 FROM dbo.AccountDeletionIdentityLinks s
            LEFT JOIN dbo.ExternalIdentities i ON i.Id = s.ExternalIdentityId
            WHERE s.OperationId = r.OperationId AND
                (i.Id IS NULL OR i.UserId <> r.UserId OR i.Issuer <> s.Issuer OR i.Subject <> s.Subject))
        OR EXISTS (SELECT 1 FROM dbo.ExternalIdentities i WHERE i.UserId = r.UserId AND NOT EXISTS
            (SELECT 1 FROM dbo.AccountDeletionIdentityLinks s WHERE s.OperationId = r.OperationId
                AND s.ExternalIdentityId = i.Id AND s.Issuer = i.Issuer AND s.Subject = i.Subject))
        OR EXISTS (SELECT 1 FROM dbo.Organizations o WHERE o.OwnerUserId = r.UserId)
        OR (r.Completed = 1 AND
            (EXISTS (SELECT 1 FROM dbo.Memberships m WHERE m.UserId = r.UserId)
             OR u.DisplayName COLLATE Latin1_General_100_BIN2 <> N'Deleted user'
             OR DATALENGTH(u.DisplayName) <> DATALENGTH(N'Deleted user')
             OR DATALENGTH(u.Email) <> 0 OR DATALENGTH(u.NormalizedEmail) <> 0))
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC dbo.usp_LockCore;
            IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests r WHERE NOT EXISTS
                (SELECT 1 FROM dbo.ExternalIdentities i WHERE i.UserId = r.UserId))
                THROW 51102, 'Account deletion state is inconsistent.', 1;
            CREATE TABLE dbo.AccountDeletionIdentityLinks (
                OperationId uniqueidentifier NOT NULL,
                ExternalIdentityId uniqueidentifier NOT NULL,
                Issuer varbinary(513) NOT NULL,
                Subject varbinary(513) NOT NULL,
                CONSTRAINT PK_AccountDeletionIdentityLinks PRIMARY KEY (OperationId, ExternalIdentityId),
                CONSTRAINT FK_AccountDeletionIdentityLinks_AccountDeletionRequests_OperationId
                    FOREIGN KEY (OperationId) REFERENCES dbo.AccountDeletionRequests(OperationId)
            );
            INSERT dbo.AccountDeletionIdentityLinks (OperationId, ExternalIdentityId, Issuer, Subject)
                SELECT r.OperationId, i.Id, i.Issuer, i.Subject FROM dbo.AccountDeletionRequests r
                JOIN dbo.ExternalIdentities i ON i.UserId = r.UserId;
            EXEC(N'CREATE TRIGGER dbo.TR_AccountDeletionRequests_IdentityLinks
                ON dbo.AccountDeletionRequests AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM inserted r WHERE NOT EXISTS
                        (SELECT 1 FROM dbo.ExternalIdentities i WHERE i.UserId = r.UserId))
                        THROW 51102, ''Account deletion identity links are missing.'', 1;
                    INSERT dbo.AccountDeletionIdentityLinks (OperationId, ExternalIdentityId, Issuer, Subject)
                        SELECT r.OperationId, i.Id, i.Issuer, i.Subject FROM inserted r
                        JOIN dbo.ExternalIdentities i ON i.UserId = r.UserId;
                END');
            CREATE ROLE AccountDeletionRecoveryRuntime AUTHORIZATION dbo;
            """);
        Procedure(migrationBuilder, $"""
            CREATE PROCEDURE dbo.usp_ListAccountDeletionRequests
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51100, 'Account deletion recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests r LEFT JOIN dbo.Users u ON u.Id = r.UserId
                        WHERE {InvalidState})
                        THROW 51102, 'Account deletion state is inconsistent.', 1;
                    DECLARE @results TABLE (OperationId uniqueidentifier, UserId uniqueidentifier,
                        Completed bit, Issuer varbinary(513), Subject varbinary(513));
                    INSERT @results
                        SELECT r.OperationId, r.UserId, r.Completed, i.Issuer, i.Subject
                        FROM dbo.AccountDeletionRequests r
                        JOIN dbo.ExternalIdentities i ON i.UserId = r.UserId;
                    COMMIT TRANSACTION;
                    SELECT OperationId, UserId, Completed, Issuer, Subject FROM @results
                        ORDER BY OperationId, Issuer, Subject;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        Procedure(migrationBuilder, $"""
            CREATE PROCEDURE dbo.usp_VerifyAccountDeletion
                @OperationId uniqueidentifier, @UserId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51100, 'Account deletion recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @OperationId IS NULL OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        OR @UserId IS NULL OR @UserId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51101, 'Invalid account deletion parameters.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests
                        WHERE (OperationId = @OperationId AND UserId <> @UserId)
                           OR (UserId = @UserId AND OperationId <> @OperationId))
                        THROW 51102, 'Account deletion operation conflicts with database state.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests r LEFT JOIN dbo.Users u ON u.Id = r.UserId
                        WHERE r.OperationId = @OperationId AND r.UserId = @UserId AND ({InvalidState}))
                        THROW 51102, 'Account deletion state is inconsistent.', 1;
                    DECLARE @result int = 0;
                    SELECT @result = CASE WHEN Completed = 1 THEN 2 ELSE 1 END
                        FROM dbo.AccountDeletionRequests WHERE OperationId = @OperationId AND UserId = @UserId;
                    COMMIT TRANSACTION;
                    SELECT @result;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        migrationBuilder.Sql("""
            GRANT EXECUTE ON dbo.usp_ListAccountDeletionRequests TO AccountDeletionRecoveryRuntime;
            GRANT EXECUTE ON dbo.usp_VerifyAccountDeletion TO AccountDeletionRecoveryRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        EXEC dbo.usp_LockCore;
        IF EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests)
            THROW 51104, 'Cannot discard account deletion identity evidence.', 1;
        DROP PROCEDURE dbo.usp_ListAccountDeletionRequests;
        DROP PROCEDURE dbo.usp_VerifyAccountDeletion;
        DROP ROLE AccountDeletionRecoveryRuntime;
        DROP TRIGGER dbo.TR_AccountDeletionRequests_IdentityLinks;
        DROP TABLE dbo.AccountDeletionIdentityLinks;
        """);

    private static void Procedure(MigrationBuilder builder, string sql) =>
        builder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
