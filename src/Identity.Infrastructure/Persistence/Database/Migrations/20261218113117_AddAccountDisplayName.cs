using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountDisplayName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Users",
                type: "nvarchar(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.Sql("EXEC(N'UPDATE dbo.Users SET DisplayName = Email WHERE Status = N''active'';');");
            foreach (var procedure in new[] { "usp_CreateStandaloneUser", "usp_CreateUserAndOrganization", "usp_CreateUserAndMembership" })
            {
                Rewrite(migrationBuilder, procedure,
                    ("INSERT dbo.Users (Id, Status, Email, NormalizedEmail)", "INSERT dbo.Users (Id, Status, Email, NormalizedEmail, DisplayName)"),
                    ("VALUES (@UserId, N'active', @Email, @NormalizedEmail)", "VALUES (@UserId, N'active', @Email, @NormalizedEmail, @Email)"));
            }

            Rewrite(migrationBuilder, "usp_CompleteAccountDeletion",
                ("SET Email = N''", "SET DisplayName = NULL, Email = N''"),
                ("AND Email = N'' AND NormalizedEmail = N''", "AND DisplayName IS NULL AND Email = N'' AND NormalizedEmail = N''"));
            Rewrite(migrationBuilder, "usp_CompleteAccountDeletionChecked",
                ("SET Email = N''", "SET DisplayName = NULL, Email = N''"),
                ("AND DATALENGTH(Email) = 0 AND DATALENGTH(NormalizedEmail) = 0",
                 "AND DisplayName IS NULL AND DATALENGTH(Email) = 0 AND DATALENGTH(NormalizedEmail) = 0"));
            foreach (var procedure in new[] { "usp_ListAccountDeletionRequests", "usp_VerifyAccountDeletion" })
            {
                Rewrite(migrationBuilder, procedure,
                    ("OR DATALENGTH(u.Email) <> 0", "OR u.DisplayName IS NOT NULL OR DATALENGTH(u.Email) <> 0"));
            }

            var update = """
                CREATE PROCEDURE dbo.usp_UpdateCurrentUserDisplayName
                    @Issuer varbinary(513), @Subject varbinary(513), @DisplayName nvarchar(max), @Updated bit OUTPUT
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @Issuer IS NULL OR @Subject IS NULL OR @DisplayName IS NULL
                            OR DATALENGTH(@DisplayName) = 0 OR DATALENGTH(@DisplayName) > 200
                            THROW 51001, 'Invalid display name parameters.', 1;
                        UPDATE u SET DisplayName = @DisplayName
                            FROM dbo.Users u JOIN dbo.ExternalIdentities i ON i.UserId = u.Id
                            WHERE i.Issuer = @Issuer AND i.Subject = @Subject AND u.Status = N'active';
                        SET @Updated = CASE WHEN @@ROWCOUNT = 1 THEN 1 ELSE 0 END;
                        COMMIT TRANSACTION;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{update.Replace("'", "''", StringComparison.Ordinal)}');");
            migrationBuilder.Sql("GRANT EXECUTE ON dbo.usp_UpdateCurrentUserDisplayName TO ApiRuntime;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Account display names cannot be discarded by rollback.");
        }

        private static void Rewrite(MigrationBuilder migrationBuilder, string procedure, params (string Old, string New)[] replacements)
        {
            static string Literal(string value) => $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";
            var sql = new System.Text.StringBuilder();
            sql.AppendLine($"DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{procedure}'));");
            sql.AppendLine("IF @definition IS NULL THROW 51110, 'Required procedure definition is unavailable.', 1;");
            sql.AppendLine("IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');");
            sql.AppendLine("IF LEFT(@definition, 15) <> N'ALTER PROCEDURE' THROW 51110, 'Unexpected procedure definition.', 1;");
            foreach (var (oldValue, newValue) in replacements)
            {
                var oldLiteral = Literal(oldValue);
                sql.AppendLine($"IF CHARINDEX({oldLiteral}, @definition) = 0 OR CHARINDEX({oldLiteral}, @definition, CHARINDEX({oldLiteral}, @definition) + 1) <> 0 THROW 51110, 'Unexpected procedure definition.', 1;");
                sql.AppendLine($"SET @definition = REPLACE(@definition, {oldLiteral}, {Literal(newValue)});");
            }
            sql.AppendLine("EXEC sys.sp_executesql @definition;");
            migrationBuilder.Sql($"EXEC(N'{sql.ToString().Replace("'", "''", StringComparison.Ordinal)}');");
        }
    }
}
