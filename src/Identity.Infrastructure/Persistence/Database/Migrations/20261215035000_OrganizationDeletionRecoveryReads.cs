using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs separately authorized, read-only organization deletion recovery operations.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261215035000_OrganizationDeletionRecoveryReads")]
public sealed class OrganizationDeletionRecoveryReads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE ROLE OrganizationDeletionRecoveryRuntime AUTHORIZATION dbo;");
        Procedure(migrationBuilder, """
            CREATE PROCEDURE dbo.usp_ListOrganizationDeletionMarkers
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51006, 'Organization deletion recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    DECLARE @markers TABLE (OperationId uniqueidentifier, OrganizationId uniqueidentifier);
                    INSERT @markers SELECT OperationId, OrganizationId FROM dbo.OrganizationDeletionMarkers;
                    COMMIT TRANSACTION;
                    SELECT OperationId, OrganizationId FROM @markers;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        Procedure(migrationBuilder, """
            CREATE PROCEDURE dbo.usp_VerifyOrganizationDeletion
                @OrganizationId uniqueidentifier, @OperationId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51006, 'Organization deletion recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @OrganizationId IS NULL OR @OperationId IS NULL
                        OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51001, 'Invalid organization deletion parameters.', 1;
                    DECLARE @same bit = 0, @conflict bit = 0;
                    IF EXISTS (SELECT 1 FROM dbo.OrganizationDeletionMarkers
                        WHERE OperationId = @OperationId AND OrganizationId = @OrganizationId)
                        SET @same = 1;
                    IF EXISTS (SELECT 1 FROM dbo.OrganizationDeletionMarkers
                        WHERE (OperationId = @OperationId AND OrganizationId <> @OrganizationId)
                           OR (OrganizationId = @OrganizationId AND OperationId <> @OperationId))
                        SET @conflict = 1;
                    IF @same = 1 AND (EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId)
                        OR EXISTS (SELECT 1 FROM dbo.Memberships WHERE OrganizationId = @OrganizationId)
                        OR EXISTS (SELECT 1 FROM dbo.Invitations WHERE OrganizationId = @OrganizationId)
                        OR EXISTS (SELECT 1 FROM dbo.OutboxSecrets WHERE OrganizationId = @OrganizationId)
                        OR NOT EXISTS (SELECT 1 FROM dbo.AuditOrganizations WHERE Id = @OrganizationId))
                        SET @conflict = 1;
                    DECLARE @result int = CASE WHEN @conflict = 1 THEN 2 WHEN @same = 1 THEN 1 ELSE 0 END;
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
            GRANT EXECUTE ON OBJECT::dbo.usp_ListOrganizationDeletionMarkers TO OrganizationDeletionRecoveryRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_VerifyOrganizationDeletion TO OrganizationDeletionRecoveryRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_ListOrganizationDeletionMarkers TO OrganizationDeletionRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_VerifyOrganizationDeletion TO OrganizationDeletionRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP ROLE OrganizationDeletionRecoveryRuntime;
        DROP PROCEDURE dbo.usp_ListOrganizationDeletionMarkers;
        DROP PROCEDURE dbo.usp_VerifyOrganizationDeletion;
        """);

    private static void Procedure(MigrationBuilder builder, string sql) =>
        builder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
