using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Provides bounded candidate reads to the dedicated organization deletion role.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261215040000_OrganizationDeletionCandidates")]
public sealed class OrganizationDeletionCandidates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var procedure = """
            CREATE PROCEDURE dbo.usp_ListOrganizationDeletionCandidates
                @Now datetimeoffset, @Limit int
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51006, 'Candidate reads require an independent transaction.', 1;
                IF @Now IS NULL OR @Now < CONVERT(datetimeoffset, '0001-01-31T00:00:00+00:00')
                    OR @Limit IS NULL OR @Limit < 1 OR @Limit > 100
                    THROW 51001, 'Invalid organization deletion parameters.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    DECLARE @candidates TABLE (Id uniqueidentifier, Version bigint, ArchivedAt datetimeoffset);
                    INSERT @candidates
                        SELECT TOP (@Limit) Id, Version, ArchivedAt FROM dbo.Organizations
                        WHERE Status = N'archived' AND ArchivedAt IS NOT NULL
                            AND ArchivedAt <= DATEADD(day, -30, @Now)
                            AND ArchivedAt <= DATEADD(day, -30, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'))
                        ORDER BY ArchivedAt, Id;
                    COMMIT TRANSACTION;
                    SELECT Id, Version FROM @candidates ORDER BY ArchivedAt, Id;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{procedure.Replace("'", "''", StringComparison.Ordinal)}');");
        migrationBuilder.Sql("GRANT EXECUTE ON OBJECT::dbo.usp_ListOrganizationDeletionCandidates TO OrganizationDeletionRuntime;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP PROCEDURE dbo.usp_ListOrganizationDeletionCandidates;");
}
