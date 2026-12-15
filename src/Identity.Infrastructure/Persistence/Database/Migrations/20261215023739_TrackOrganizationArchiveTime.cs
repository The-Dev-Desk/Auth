using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Records when organizations are archived without scheduling deletion.</summary>
    public partial class TrackOrganizationArchiveTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ArchivedAt",
                table: "Organizations",
                type: "datetimeoffset",
                nullable: true);

            UpdateProcedures(migrationBuilder, true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            UpdateProcedures(migrationBuilder, false);
            migrationBuilder.DropColumn(
                name: "ArchivedAt",
                table: "Organizations");
        }

        private static void UpdateProcedures(MigrationBuilder migrationBuilder, bool trackArchiveTime)
        {
            var archiveTime = trackArchiveTime ? ", ArchivedAt = CASE WHEN @Archive = 1 THEN TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') ELSE ArchivedAt END" : "";
            var restoredTime = trackArchiveTime ? ", ArchivedAt = NULL" : "";
            var update = $"""
                ALTER PROCEDURE dbo.usp_UpdateOrganization
                    @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @Name nvarchar(max), @Archive bit
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @OrganizationId IS NULL OR @ExpectedVersion IS NULL OR @Archive IS NULL
                            OR (@Archive = 0 AND (@Name IS NULL OR DATALENGTH(@Name) > 400))
                            THROW 51001, 'Invalid organization update parameters.', 1;
                        UPDATE dbo.Organizations SET Name = CASE WHEN @Archive = 1 THEN Name ELSE @Name END,
                            Status = CASE WHEN @Archive = 1 THEN N'archived' ELSE Status END, Version = Version + 1{archiveTime}
                            WHERE Id = @OrganizationId AND Status = N'active' AND Version = @ExpectedVersion;
                        IF @@ROWCOUNT <> 1 THROW 51002, 'Organization state changed.', 1;
                        COMMIT TRANSACTION;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            var restore = $"""
                ALTER PROCEDURE dbo.usp_RestoreOrganization
                    @OrganizationId uniqueidentifier, @OwnerUserId uniqueidentifier, @ExpectedVersion bigint
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @OrganizationId IS NULL OR @OwnerUserId IS NULL OR @ExpectedVersion IS NULL
                            THROW 51001, 'Invalid organization restore parameters.', 1;
                        IF NOT EXISTS (
                            SELECT 1 FROM dbo.Organizations o
                            JOIN dbo.Users u ON u.Id = o.OwnerUserId AND u.Status = N'active'
                            JOIN dbo.Memberships m ON m.OrganizationId = o.Id AND m.UserId = o.OwnerUserId
                                AND m.RoleCode = N'Owner' AND m.IsActive = 1
                            WHERE o.Id = @OrganizationId AND o.OwnerUserId = @OwnerUserId
                                AND o.Status = N'archived' AND o.Version = @ExpectedVersion)
                            THROW 51002, 'Organization state changed.', 1;
                        UPDATE dbo.Organizations SET Status = N'active', Version = Version + 1{restoredTime}
                            WHERE Id = @OrganizationId;
                        COMMIT TRANSACTION;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{update.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.Sql($"EXEC(N'{restore.Replace("'", "''", StringComparison.Ordinal)}');");
        }
    }
}
