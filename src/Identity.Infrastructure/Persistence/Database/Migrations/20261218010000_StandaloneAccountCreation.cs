using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Allows the API runtime to create an account without an organization.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261218010000_StandaloneAccountCreation")]
public sealed class StandaloneAccountCreation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC(N'CREATE PROCEDURE dbo.usp_CreateStandaloneUser
                @UserId uniqueidentifier, @Email nvarchar(max), @NormalizedEmail nvarchar(max)
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @UserId IS NULL OR @Email IS NULL OR DATALENGTH(@Email) = 0 OR DATALENGTH(@Email) > 640
                        OR @NormalizedEmail IS NULL OR DATALENGTH(@NormalizedEmail) = 0 OR DATALENGTH(@NormalizedEmail) > 640
                        THROW 51001, ''Invalid account creation parameters.'', 1;
                    INSERT dbo.Users (Id, Status, Email, NormalizedEmail)
                        VALUES (@UserId, N''active'', @Email, @NormalizedEmail);
                    COMMIT TRANSACTION;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END');
            GRANT EXECUTE ON OBJECT::dbo.usp_CreateStandaloneUser TO ApiRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP PROCEDURE dbo.usp_CreateStandaloneUser;");
    }
}
