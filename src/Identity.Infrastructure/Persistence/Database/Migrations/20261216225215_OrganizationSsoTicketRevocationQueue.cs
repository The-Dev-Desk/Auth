using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationSsoTicketRevocationQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RevocationRequiredAt",
                table: "OrganizationSsoTickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.Sql("""
                REVOKE UPDATE ON OBJECT::dbo.OrganizationSsoTickets FROM ApiRuntime;
                GRANT UPDATE (RevocationRequiredAt, RevocationRequestedAt, LastRevocationAttemptAt)
                    ON OBJECT::dbo.OrganizationSsoTickets TO ApiRuntime;
                """);
            var procedure = """
                CREATE PROCEDURE dbo.usp_DeleteExpiredSsoTickets @MaximumCount int
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF @MaximumCount IS NULL OR @MaximumCount < 1 OR @MaximumCount > 1000
                        THROW 51000, 'Invalid SSO ticket cleanup batch size.', 1;
                    ;WITH expired AS (
                        SELECT TOP (@MaximumCount) Id FROM dbo.OrganizationSsoTickets
                            WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                        WHERE CreatedAt <= TODATETIMEOFFSET(DATEADD(day, -7, SYSUTCDATETIME()), '+00:00')
                        ORDER BY CreatedAt, Id
                    )
                    DELETE target FROM dbo.OrganizationSsoTickets AS target JOIN expired ON expired.Id = target.Id;
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{procedure.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.Sql("GRANT EXECUTE ON OBJECT::dbo.usp_DeleteExpiredSsoTickets TO ApiRuntime;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP PROCEDURE dbo.usp_DeleteExpiredSsoTickets;");
            migrationBuilder.Sql("""
                REVOKE UPDATE (RevocationRequiredAt, RevocationRequestedAt, LastRevocationAttemptAt)
                    ON OBJECT::dbo.OrganizationSsoTickets FROM ApiRuntime;
                GRANT UPDATE ON OBJECT::dbo.OrganizationSsoTickets TO ApiRuntime;
                """);
            migrationBuilder.DropColumn(
                name: "RevocationRequiredAt",
                table: "OrganizationSsoTickets");
        }
    }
}
