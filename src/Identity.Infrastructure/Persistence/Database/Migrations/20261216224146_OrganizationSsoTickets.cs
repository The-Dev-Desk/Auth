using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationSsoTickets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationSsoTickets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProfileId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    KeyVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Nonce = table.Column<byte[]>(type: "varbinary(12)", nullable: false),
                    Ciphertext = table.Column<byte[]>(type: "varbinary(2048)", nullable: false),
                    Tag = table.Column<byte[]>(type: "varbinary(16)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationSsoTickets", x => x.Id);
                    table.CheckConstraint("CK_OrganizationSsoTickets_Ciphertext", "DATALENGTH([Ciphertext]) BETWEEN 1 AND 2048");
                    table.CheckConstraint("CK_OrganizationSsoTickets_KeyVersion", "LTRIM(RTRIM([KeyVersion])) <> N''");
                    table.CheckConstraint("CK_OrganizationSsoTickets_Nonce", "DATALENGTH([Nonce]) = 12");
                    table.CheckConstraint("CK_OrganizationSsoTickets_Tag", "DATALENGTH([Tag]) = 16");
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationSsoTickets_OrganizationId_ActorUserId",
                table: "OrganizationSsoTickets",
                columns: new[] { "OrganizationId", "ActorUserId" });

            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON OBJECT::dbo.OrganizationSsoTickets TO ApiRuntime;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationSsoTickets");
        }
    }
}
