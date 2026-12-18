using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Atomically records and verifies organization deletion operations.</summary>
    public partial class RecordOrganizationDeletionMarker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationDeletionMarkers",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationDeletionMarkers", x => x.OperationId);
                    table.ForeignKey(
                        name: "FK_OrganizationDeletionMarkers_AuditOrganizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "AuditOrganizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationDeletionMarkers_OrganizationId",
                table: "OrganizationDeletionMarkers",
                column: "OrganizationId",
                unique: true);

            var procedure = """
                ALTER PROCEDURE dbo.usp_DeleteArchivedOrganization
                    @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @Now datetimeoffset,
                    @OperationId uniqueidentifier, @Verify tinyint = 0
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF @@TRANCOUNT <> 0
                        THROW 51006, 'Organization deletion requires an independent transaction.', 1;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @OrganizationId IS NULL OR @OperationId IS NULL OR @Verify IS NULL OR @Verify > 2
                            OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)
                            OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                            THROW 51001, 'Invalid organization deletion parameters.', 1;
                        IF @Verify = 2
                        BEGIN
                            DECLARE @markers TABLE (OperationId uniqueidentifier, OrganizationId uniqueidentifier);
                            INSERT @markers SELECT OperationId, OrganizationId FROM dbo.OrganizationDeletionMarkers;
                            COMMIT TRANSACTION;
                            SELECT OperationId, OrganizationId FROM @markers;
                            RETURN;
                        END;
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
                        IF @Verify = 1
                        BEGIN
                            COMMIT TRANSACTION;
                            SELECT CASE WHEN @conflict = 1 THEN 2 WHEN @same = 1 THEN 1 ELSE 0 END;
                            RETURN;
                        END;
                        IF @conflict = 1 THROW 51002, 'Organization deletion marker conflicts with database state.', 1;
                        IF @same = 1
                        BEGIN
                            COMMIT TRANSACTION;
                            SELECT 1;
                            RETURN;
                        END;
                        IF @ExpectedVersion IS NULL OR @Now IS NULL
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
                            SELECT 0;
                            RETURN;
                        END;
                        DELETE dbo.OutboxSecrets WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Invitations WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Memberships WHERE OrganizationId = @OrganizationId;
                        DELETE dbo.Organizations WHERE Id = @OrganizationId AND Version = @ExpectedVersion;
                        IF @@ROWCOUNT <> 1 THROW 51002, 'Organization state changed.', 1;
                        INSERT dbo.OrganizationDeletionMarkers (OperationId, OrganizationId)
                            VALUES (@OperationId, @OrganizationId);
                        COMMIT TRANSACTION;
                        SELECT 1;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{procedure.Replace("'", "''", StringComparison.Ordinal)}');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.OrganizationDeletionMarkers)
                    THROW 51008, 'Cannot downgrade while organization deletion markers exist.', 1;
                """);
            var procedure = """
                ALTER PROCEDURE dbo.usp_DeleteArchivedOrganization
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
            migrationBuilder.DropTable(
                name: "OrganizationDeletionMarkers");
        }
    }
}
