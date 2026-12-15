using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class RemoveUserNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var procedure in new[] { "usp_CreateUserAndOrganization", "usp_CreateUserAndMembership" })
            {
                Rewrite(migrationBuilder, procedure,
                    ("@UserId uniqueidentifier, @DisplayName nvarchar(max), @Email nvarchar(max),",
                     "@UserId uniqueidentifier, @Email nvarchar(max),"),
                    ("OR @DisplayName IS NULL OR DATALENGTH(@DisplayName) > 400", ""),
                    ("INSERT dbo.Users (Id, Status, DisplayName, Email, NormalizedEmail)",
                     "INSERT dbo.Users (Id, Status, Email, NormalizedEmail)"),
                    ("VALUES (@UserId, N'active', @DisplayName, @Email, @NormalizedEmail)",
                     "VALUES (@UserId, N'active', @Email, @NormalizedEmail)"));
            }

            Rewrite(migrationBuilder, "usp_CompleteAccountDeletion",
                (" AND DisplayName = N'Deleted user'", ""),
                ("SET DisplayName = N'Deleted user', Email = N''", "SET Email = N''"));
            Rewrite(migrationBuilder, "usp_CompleteAccountDeletionChecked",
                ("AND DisplayName COLLATE Latin1_General_100_BIN2 = N'Deleted user'", ""),
                ("AND DATALENGTH(DisplayName) = DATALENGTH(N'Deleted user')", ""),
                ("SET DisplayName = N'Deleted user', Email = N''", "SET Email = N''"));
            foreach (var procedure in new[] { "usp_ListAccountDeletionRequests", "usp_VerifyAccountDeletion" })
            {
                Rewrite(migrationBuilder, procedure,
                    ("OR u.DisplayName COLLATE Latin1_General_100_BIN2 <> N'Deleted user'", ""),
                    ("OR DATALENGTH(u.DisplayName) <> DATALENGTH(N'Deleted user')", ""));
            }

            migrationBuilder.Sql("DROP PROCEDURE dbo.usp_UpdateTenantDisplayName;");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Memberships_TenantDisplayName",
                table: "Memberships");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "TenantDisplayName",
                table: "Memberships");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("User names cannot be restored after removal.");
        }

        private static void Rewrite(MigrationBuilder migrationBuilder, string procedure, params (string Old, string New)[] replacements)
        {
            static string Literal(string value) => $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";

            var statements = new System.Text.StringBuilder();
            statements.AppendLine($"DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{procedure}'));");
            statements.AppendLine("IF @definition IS NULL THROW 51110, 'Required procedure definition is unavailable.', 1;");
            foreach (var (oldValue, newValue) in replacements.Prepend(("CREATE PROCEDURE ", "ALTER PROCEDURE ")))
            {
                var oldLiteral = Literal(oldValue);
                statements.AppendLine($"IF CHARINDEX({oldLiteral}, @definition) = 0 OR CHARINDEX({oldLiteral}, @definition, CHARINDEX({oldLiteral}, @definition) + 1) <> 0 THROW 51110, 'Unexpected procedure definition.', 1;");
                statements.AppendLine($"SET @definition = REPLACE(@definition, {oldLiteral}, {Literal(newValue)});");
            }
            statements.AppendLine("IF CHARINDEX(N'DisplayName', @definition) <> 0 THROW 51110, 'Unexpected display-name dependency.', 1;");
            statements.AppendLine("EXEC sys.sp_executesql @definition;");
            migrationBuilder.Sql(statements.ToString());
        }
    }
}
