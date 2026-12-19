using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class RestrictMemberDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                """);
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") });
            migrationBuilder.Sql("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                """);
            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                columnTypes: new[] { "uniqueidentifier", "uniqueidentifier" },
                values: new object[,]
                {
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") }
                });
            migrationBuilder.Sql("ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;");
        }
    }
}
