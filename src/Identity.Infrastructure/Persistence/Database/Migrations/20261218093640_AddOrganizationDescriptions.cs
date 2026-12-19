using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationDescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Organizations",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            foreach (var procedure in new[] { "usp_CreateOrganization", "usp_CreateUserAndOrganization" })
            {
                RewriteCreationProcedure(migrationBuilder, procedure, true);
            }

            var update = """
                ALTER PROCEDURE dbo.usp_UpdateOrganization
                    @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @Name nvarchar(max), @Archive bit,
                    @Description nvarchar(max) = NULL, @UpdateDescription bit = 0
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @OrganizationId IS NULL OR @ExpectedVersion IS NULL OR @Archive IS NULL OR @UpdateDescription IS NULL
                            OR (@Archive = 0 AND (@Name IS NULL OR DATALENGTH(@Name) > 400))
                            OR DATALENGTH(@Description) > 2000
                            THROW 51001, 'Invalid organization update parameters.', 1;
                        UPDATE dbo.Organizations SET Name = CASE WHEN @Archive = 1 THEN Name ELSE @Name END,
                            Description = CASE WHEN @Archive = 0 AND @UpdateDescription = 1 THEN @Description ELSE Description END,
                            Status = CASE WHEN @Archive = 1 THEN N'archived' ELSE Status END, Version = Version + 1,
                            ArchivedAt = CASE WHEN @Archive = 1 THEN TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') ELSE ArchivedAt END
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
            migrationBuilder.Sql($"EXEC(N'{update.Replace("'", "''", StringComparison.Ordinal)}');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.Organizations WHERE Description IS NOT NULL)
                    THROW 51222, 'Organization descriptions must be retained before rolling back.', 1;
                """);
            foreach (var procedure in new[] { "usp_CreateOrganization", "usp_CreateUserAndOrganization" })
            {
                RewriteCreationProcedure(migrationBuilder, procedure, false);
            }
            var update = """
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
                            Status = CASE WHEN @Archive = 1 THEN N'archived' ELSE Status END, Version = Version + 1,
                            ArchivedAt = CASE WHEN @Archive = 1 THEN TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00') ELSE ArchivedAt END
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
            migrationBuilder.Sql($"EXEC(N'{update.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.DropColumn(name: "Description", table: "Organizations");
        }

        private static void RewriteCreationProcedure(MigrationBuilder migrationBuilder, string procedure, bool addDescription)
        {
            static string Literal(string value) => $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";
            var replacements = new (string Old, string New)[]
            {
                ("@MembershipId uniqueidentifier", "@MembershipId uniqueidentifier, @Description nvarchar(max) = NULL"),
                ("OR @OrganizationName IS NULL OR DATALENGTH(@OrganizationName) > 400",
                 "OR @OrganizationName IS NULL OR DATALENGTH(@OrganizationName) > 400 OR DATALENGTH(@Description) > 2000"),
                ("INSERT dbo.Organizations (Id, Name, Status, OwnerUserId)",
                 "INSERT dbo.Organizations (Id, Name, Status, OwnerUserId, Description)"),
                ("VALUES (@OrganizationId, @OrganizationName, N'active', @UserId)",
                 "VALUES (@OrganizationId, @OrganizationName, N'active', @UserId, @Description)")
            };
            var statements = new System.Text.StringBuilder();
            statements.AppendLine($"DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{procedure}'));");
            statements.AppendLine("IF @definition IS NULL THROW 51110, 'Required procedure definition is unavailable.', 1;");
            statements.AppendLine("IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');");
            statements.AppendLine("IF LEFT(@definition, 15) <> N'ALTER PROCEDURE' THROW 51110, 'Unexpected procedure definition.', 1;");
            foreach (var (addedOld, addedNew) in replacements)
            {
                var (oldValue, newValue) = addDescription ? (addedOld, addedNew) : (addedNew, addedOld);
                var oldLiteral = Literal(oldValue);
                statements.AppendLine($"IF CHARINDEX({oldLiteral}, @definition) = 0 OR CHARINDEX({oldLiteral}, @definition, CHARINDEX({oldLiteral}, @definition) + 1) <> 0 THROW 51110, 'Unexpected procedure definition.', 1;");
                statements.AppendLine($"SET @definition = REPLACE(@definition, {oldLiteral}, {Literal(newValue)});");
            }
            statements.AppendLine("EXEC sys.sp_executesql @definition;");
            migrationBuilder.Sql($"EXEC(N'{statements.ToString().Replace("'", "''", StringComparison.Ordinal)}');");
        }
    }
}
