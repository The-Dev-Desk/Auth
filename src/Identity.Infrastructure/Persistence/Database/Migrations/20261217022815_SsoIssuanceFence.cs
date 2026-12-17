using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class SsoIssuanceFence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IssuanceOperationId",
                table: "OrganizationSsoConnections",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER dbo.TR_OrganizationSsoConnections_ProtectIssuance
                ON dbo.OrganizationSsoConnections AFTER DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted WHERE IssuanceOperationId IS NOT NULL)
                        THROW 51211, ''Cannot delete unresolved SSO issuance fences.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM dbo.OrganizationSsoConnections WITH (UPDLOCK, HOLDLOCK) WHERE IssuanceOperationId IS NOT NULL)
                    THROW 51210, 'Cannot remove unresolved SSO issuance fences.', 1;
                DROP TRIGGER dbo.TR_OrganizationSsoConnections_ProtectIssuance;
                """);
            migrationBuilder.DropColumn(
                name: "IssuanceOperationId",
                table: "OrganizationSsoConnections");
        }
    }
}
