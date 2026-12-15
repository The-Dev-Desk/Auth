using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Adds an atomic operation for restoring an archived organization.</summary>
    public partial class RestoreArchivedOrganizations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var sql = """
                CREATE PROCEDURE dbo.usp_RestoreOrganization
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
                        UPDATE dbo.Organizations SET Status = N'active', Version = Version + 1
                            WHERE Id = @OrganizationId;
                        COMMIT TRANSACTION;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.Sql("GRANT EXECUTE ON OBJECT::dbo.usp_RestoreOrganization TO CoreRuntime;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE dbo.usp_RestoreOrganization;");
        }
    }
}
