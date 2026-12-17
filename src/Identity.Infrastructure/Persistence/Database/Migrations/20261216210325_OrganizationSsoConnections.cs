using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationSsoConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationSsoConnections",
                columns: table => new
                {
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConnectionName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ConnectionId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_OrganizationSsoConnections_Version")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationSsoConnections", x => x.OrganizationId);
                    table.CheckConstraint("CK_OrganizationSsoConnections_ActiveId", "[Status] <> N'active' OR [ConnectionId] IS NOT NULL");
                    table.CheckConstraint("CK_OrganizationSsoConnections_Status", "[Status] IN (N'pending', N'active', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
                    table.ForeignKey(
                        name: "FK_OrganizationSsoConnections_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationSsoConnections_ConnectionId",
                table: "OrganizationSsoConnections",
                column: "ConnectionId",
                unique: true,
                filter: "[ConnectionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationSsoConnections_ConnectionName",
                table: "OrganizationSsoConnections",
                column: "ConnectionName",
                unique: true);

            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON OBJECT::dbo.OrganizationSsoConnections TO ApiRuntime;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationSsoConnections");
        }
    }
}
