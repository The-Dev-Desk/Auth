using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Retains immutable audit history when an eligible organization is deleted.</summary>
    public partial class RetainOrganizationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("EXEC dbo.usp_LockCore;");
            migrationBuilder.DropForeignKey(
                name: "FK_AuditRecords_Organizations_OrganizationId",
                table: "AuditRecords");

            migrationBuilder.CreateTable(
                name: "AuditOrganizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditOrganizations", x => x.Id);
                });

            migrationBuilder.Sql("INSERT dbo.AuditOrganizations (Id) SELECT Id FROM dbo.Organizations;");
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER dbo.TR_Organizations_AuditKey ON dbo.Organizations AFTER INSERT AS
                BEGIN
                    SET NOCOUNT ON;
                    INSERT dbo.AuditOrganizations (Id) SELECT Id FROM inserted;
                END');
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditRecords_AuditOrganizations_OrganizationId",
                table: "AuditRecords",
                column: "OrganizationId",
                principalTable: "AuditOrganizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            var procedure = """
                CREATE PROCEDURE dbo.usp_DeleteArchivedOrganization
                    @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @Now datetimeoffset
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @OrganizationId IS NULL OR @ExpectedVersion IS NULL OR @Now IS NULL
                            THROW 51001, 'Invalid organization deletion parameters.', 1;
                        SET @Now = SWITCHOFFSET(@Now, '+00:00');
                        IF @Now < CONVERT(datetimeoffset, '0001-01-31T00:00:00+00:00')
                            THROW 51001, 'Invalid organization deletion parameters.', 1;
                        IF NOT EXISTS (
                            SELECT 1 FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK)
                            WHERE Id = @OrganizationId AND Status = N'archived' AND Version = @ExpectedVersion
                                AND ArchivedAt IS NOT NULL AND ArchivedAt <= DATEADD(day, -30, @Now)
                                AND ArchivedAt <= DATEADD(day, -30, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')))
                        BEGIN
                            COMMIT TRANSACTION;
                            SELECT CONVERT(bit, 0);
                            RETURN;
                        END;
                        DELETE dbo.OutboxSecrets WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Invitations WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Memberships WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Organizations WHERE Id = @OrganizationId AND Version = @ExpectedVersion;
                        IF @@ROWCOUNT <> 1 THROW 51002, 'Organization state changed.', 1;
                        COMMIT TRANSACTION;
                        SELECT CONVERT(bit, 1);
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{procedure.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.Sql("""
                CREATE ROLE OrganizationDeletionRuntime AUTHORIZATION dbo;
                GRANT EXECUTE ON OBJECT::dbo.usp_DeleteArchivedOrganization TO OrganizationDeletionRuntime;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.AuditRecords a
                    WHERE a.OrganizationId IS NOT NULL AND NOT EXISTS
                        (SELECT 1 FROM dbo.Organizations o WHERE o.Id = a.OrganizationId))
                    THROW 51008, 'Cannot downgrade while retained audit records reference deleted organizations.', 1;
                DROP ROLE OrganizationDeletionRuntime;
                DROP PROCEDURE dbo.usp_DeleteArchivedOrganization;
                DROP TRIGGER dbo.TR_Organizations_AuditKey;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_AuditRecords_AuditOrganizations_OrganizationId",
                table: "AuditRecords");

            migrationBuilder.DropTable(
                name: "AuditOrganizations");

            migrationBuilder.AddForeignKey(
                name: "FK_AuditRecords_Organizations_OrganizationId",
                table: "AuditRecords",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
