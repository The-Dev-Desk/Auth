using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Identity.Infrastructure.Persistence.Database.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationRolesV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.Memberships WHERE RoleCode IN (N'Manager', N'User', N'ReadOnly'))
                    OR EXISTS (SELECT 1 FROM dbo.Invitations WHERE RoleCode IN (N'Manager', N'User', N'ReadOnly'))
                    THROW 51220, 'Existing role assignments require a reviewed transition.', 1;
                DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                DISABLE TRIGGER dbo.TR_Roles_Protect ON dbo.Roles;
                """);
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("bf34f2a4-ccc4-241a-1b1e-c1d608569a44"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("c453f89f-bdb5-8639-5190-6747d06a6eb8"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("edafd09a-fa1d-9de5-d063-93d01426fa1e"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyValues: new object[] { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") });

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Id",
                keyValues: new object[]
                {
                    new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea"),
                    new Guid("b597c5df-2221-1480-66c7-01df3764246c"),
                    new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07")
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Code" },
                values: new object[] { new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8"), "Member" });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                values: new object[,]
                {
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") }
                });
            migrationBuilder.Sql("""
                ENABLE TRIGGER dbo.TR_Roles_Protect ON dbo.Roles;
                ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                EXEC(N'ALTER PROCEDURE dbo.usp_LockCore
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE session_id = @@SPID AND transaction_isolation_level = 5)
                        THROW 51007, ''Snapshot isolation is not supported for foundation mutations.'', 1;
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = N''Identity.Database.Core'', @LockMode = ''Exclusive'',
                        @LockOwner = ''Transaction'', @LockTimeout = 30000, @DbPrincipal = ''public'';
                    IF @result < 0 THROW 51000, ''Could not acquire the foundation mutation lock.'', 1;
                END');
                EXEC(N'ALTER PROCEDURE dbo.usp_ValidateMemberRole
                    @OrganizationId uniqueidentifier, @RoleCode nvarchar(max)
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF @OrganizationId IS NULL OR @RoleCode IS NULL OR DATALENGTH(@RoleCode) > 128
                        OR DATALENGTH(@RoleCode) <> DATALENGTH(RTRIM(@RoleCode))
                        OR @RoleCode COLLATE Latin1_General_100_BIN2 NOT IN (N''Admin'', N''Member'')
                        OR NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code = @RoleCode COLLATE Latin1_General_100_BIN2)
                        OR NOT EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId AND Status = N''active'')
                        THROW 51001, ''Invalid foundation role or organization.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC dbo.usp_LockCore;
                IF EXISTS (SELECT 1 FROM dbo.Memberships WHERE RoleCode = N'Member')
                    OR EXISTS (SELECT 1 FROM dbo.Invitations WHERE RoleCode = N'Member')
                    THROW 51221, 'Member roles require a reviewed transition before rollback.', 1;
                DISABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                DISABLE TRIGGER dbo.TR_Roles_Protect ON dbo.Roles;
                """);
            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uniqueidentifier", "uniqueidentifier" },
                keyValues: new object[] { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uniqueidentifier", "uniqueidentifier" },
                keyValues: new object[] { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionId", "RoleId" },
                keyColumnTypes: new[] { "uniqueidentifier", "uniqueidentifier" },
                keyValues: new object[] { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8") });

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Id",
                keyColumnType: "uniqueidentifier",
                keyValue: new Guid("8718cb2f-45b5-7652-d154-c6c71b4cb7e8"));

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Code" },
                columnTypes: new[] { "uniqueidentifier", "nvarchar(64)" },
                values: new object[,]
                {
                    { new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea"), "Manager" },
                    { new Guid("b597c5df-2221-1480-66c7-01df3764246c"), "ReadOnly" },
                    { new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07"), "User" }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
                columnTypes: new[] { "uniqueidentifier", "uniqueidentifier" },
                values: new object[,]
                {
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("bf34f2a4-ccc4-241a-1b1e-c1d608569a44"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("c453f89f-bdb5-8639-5190-6747d06a6eb8"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("edafd09a-fa1d-9de5-d063-93d01426fa1e"), new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea") },
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("b597c5df-2221-1480-66c7-01df3764246c") },
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") }
                });
            migrationBuilder.Sql("""
                ENABLE TRIGGER dbo.TR_Roles_Protect ON dbo.Roles;
                ENABLE TRIGGER dbo.TR_RolePermissions_Protect ON dbo.RolePermissions;
                EXEC(N'ALTER PROCEDURE dbo.usp_LockCore
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE session_id = @@SPID AND transaction_isolation_level = 5)
                        THROW 51007, ''Snapshot isolation is not supported for foundation mutations.'', 1;
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = N''Auth.Database.Core'', @LockMode = ''Exclusive'',
                        @LockOwner = ''Transaction'', @LockTimeout = 30000, @DbPrincipal = ''public'';
                    IF @result < 0 THROW 51000, ''Could not acquire the foundation mutation lock.'', 1;
                    EXEC @result = sys.sp_getapplock @Resource = N''Identity.Database.Core'', @LockMode = ''Exclusive'',
                        @LockOwner = ''Transaction'', @LockTimeout = 30000, @DbPrincipal = ''public'';
                    IF @result < 0 THROW 51000, ''Could not acquire the foundation mutation lock.'', 1;
                END');
                EXEC(N'ALTER PROCEDURE dbo.usp_ValidateMemberRole
                    @OrganizationId uniqueidentifier, @RoleCode nvarchar(max)
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF @OrganizationId IS NULL OR @RoleCode IS NULL OR DATALENGTH(@RoleCode) > 128
                        OR DATALENGTH(@RoleCode) <> DATALENGTH(RTRIM(@RoleCode))
                        OR @RoleCode COLLATE Latin1_General_100_BIN2 = N''Owner''
                        OR NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code = @RoleCode COLLATE Latin1_General_100_BIN2)
                        OR NOT EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId AND Status = N''active'')
                        THROW 51001, ''Invalid foundation role or organization.'', 1;
                END');
                """);
        }
    }
}
