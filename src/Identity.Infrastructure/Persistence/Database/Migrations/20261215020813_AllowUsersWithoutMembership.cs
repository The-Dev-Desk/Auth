using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Allows a non-owner's final membership to be removed without deleting the user.</summary>
    public partial class AllowUsersWithoutMembership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            ReplaceRemovalProcedure(migrationBuilder, requireMembership: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.Users u WHERE NOT EXISTS
                    (SELECT 1 FROM dbo.Memberships m WHERE m.UserId = u.Id))
                    THROW 51008, 'Cannot restore the membership requirement while users have no memberships.', 1;
                """);
            ReplaceRemovalProcedure(migrationBuilder, requireMembership: true);
        }

        private static void ReplaceRemovalProcedure(MigrationBuilder migrationBuilder, bool requireMembership)
        {
            var membershipCheck = requireMembership ? """
                IF (SELECT COUNT_BIG(*) FROM dbo.Memberships WHERE UserId = @UserId) <= 1
                    THROW 51004, 'A registered user must retain a membership.', 1;
                """ : string.Empty;
            var sql = $"""
                ALTER PROCEDURE dbo.usp_RemoveMembership
                    @OrganizationId uniqueidentifier, @MembershipId uniqueidentifier, @ExpectedVersion bigint
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        DECLARE @UserId uniqueidentifier;
                        IF @OrganizationId IS NULL OR @MembershipId IS NULL OR @ExpectedVersion IS NULL
                            THROW 51001, 'Invalid foundation membership parameters.', 1;
                        SELECT @UserId = UserId FROM dbo.Memberships
                            WHERE Id = @MembershipId AND OrganizationId = @OrganizationId AND Version = @ExpectedVersion;
                        IF @UserId IS NULL
                            THROW 51002, 'Membership is unavailable or its version has changed.', 1;
                        IF EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId AND OwnerUserId = @UserId)
                            THROW 51003, 'The designated owner membership cannot be removed.', 1;
                        {membershipCheck}
                        DELETE dbo.Memberships WHERE Id = @MembershipId;
                        COMMIT TRANSACTION;
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
        }
    }
}
