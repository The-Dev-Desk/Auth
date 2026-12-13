using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Auth.Infrastructure.Persistence.Database.Migrations
{
    /// <summary>Creates the initial authentication schema, catalog seeds, and database operations.</summary>
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdempotencyRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrincipalHash = table.Column<byte[]>(type: "varbinary(32)", nullable: false),
                    Operation = table.Column<byte[]>(type: "varbinary(129)", nullable: false),
                    Key = table.Column<byte[]>(type: "varbinary(129)", nullable: false),
                    RequestHash = table.Column<byte[]>(type: "varbinary(32)", nullable: false),
                    ResponseJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotencyRecords", x => x.Id);
                    table.CheckConstraint("CK_IdempotencyRecords_Key", "DATALENGTH([Key]) BETWEEN 2 AND 129 AND SUBSTRING([Key], DATALENGTH([Key]), 1) = 0x01");
                    table.CheckConstraint("CK_IdempotencyRecords_Operation", "DATALENGTH([Operation]) BETWEEN 2 AND 129 AND SUBSTRING([Operation], DATALENGTH([Operation]), 1) = 0x01");
                    table.CheckConstraint("CK_IdempotencyRecords_PrincipalHash", "DATALENGTH([PrincipalHash]) = 32");
                    table.CheckConstraint("CK_IdempotencyRecords_RequestHash", "DATALENGTH([RequestHash]) = 32");
                    table.CheckConstraint("CK_IdempotencyRecords_ResponseJson", "ISJSON([ResponseJson]) = 1");
                });

            migrationBuilder.CreateTable(
                name: "Permissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Permissions", x => x.Id);
                    table.CheckConstraint("CK_Permissions_Code", "DATALENGTH([Code]) = DATALENGTH(RTRIM([Code]))");
                });

            migrationBuilder.CreateTable(
                name: "ProviderEventReceipts",
                columns: table => new
                {
                    Issuer = table.Column<byte[]>(type: "varbinary(513)", nullable: false),
                    EventId = table.Column<byte[]>(type: "varbinary(257)", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderEventReceipts", x => new { x.Issuer, x.EventId });
                    table.CheckConstraint("CK_ProviderEventReceipts_EventId", "DATALENGTH([EventId]) BETWEEN 2 AND 257 AND SUBSTRING([EventId], DATALENGTH([EventId]), 1) = 0x01");
                    table.CheckConstraint("CK_ProviderEventReceipts_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
                });

            migrationBuilder.CreateTable(
                name: "ProviderIngestionCheckpoints",
                columns: table => new
                {
                    Issuer = table.Column<byte[]>(type: "varbinary(513)", nullable: false),
                    NextUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_ProviderIngestionCheckpoints_Version")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderIngestionCheckpoints", x => x.Issuer);
                    table.CheckConstraint("CK_ProviderIngestionCheckpoints_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
                    table.CheckConstraint("CK_ProviderIngestionCheckpoints_Url", "LTRIM(RTRIM([NextUrl])) <> N''");
                });

            migrationBuilder.CreateTable(
                name: "Roles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Roles", x => x.Id);
                    table.UniqueConstraint("AK_Roles_Code", x => x.Code);
                    table.CheckConstraint("CK_Roles_Code", "DATALENGTH([Code]) = DATALENGTH(RTRIM([Code]))");
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    InvariantRevision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_Users_InvariantRevision")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                    table.CheckConstraint("CK_Users_Status", "[Status] IN (N'active', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
                });

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    RoleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => new { x.RoleId, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_RolePermissions_Permissions_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "Permissions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Roles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "Roles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExternalIdentities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Issuer = table.Column<byte[]>(type: "varbinary(513)", nullable: false),
                    Subject = table.Column<byte[]>(type: "varbinary(513)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalIdentities", x => x.Id);
                    table.CheckConstraint("CK_ExternalIdentities_Issuer", "DATALENGTH([Issuer]) BETWEEN 2 AND 513 AND SUBSTRING([Issuer], DATALENGTH([Issuer]), 1) = 0x01");
                    table.CheckConstraint("CK_ExternalIdentities_Subject", "DATALENGTH([Subject]) BETWEEN 2 AND 513 AND SUBSTRING([Subject], DATALENGTH([Subject]), 1) = 0x01");
                    table.ForeignKey(
                        name: "FK_ExternalIdentities_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Organizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    OwnerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_Organizations_Version"),
                    InvariantRevision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_Organizations_InvariantRevision")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizations", x => x.Id);
                    table.CheckConstraint("CK_Organizations_Status", "[Status] IN (N'active', N'archived', N'disabled') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
                    table.ForeignKey(
                        name: "FK_Organizations_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AuditRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    SubjectUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TargetType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TargetId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditRecords", x => x.Id);
                    table.CheckConstraint("CK_AuditRecords_AfterJson", "[AfterJson] IS NULL OR ISJSON([AfterJson]) = 1");
                    table.CheckConstraint("CK_AuditRecords_BeforeJson", "[BeforeJson] IS NULL OR ISJSON([BeforeJson]) = 1");
                    table.ForeignKey(
                        name: "FK_AuditRecords_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Invitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    NormalizedEmail = table.Column<byte[]>(type: "varbinary(1281)", nullable: false),
                    RoleCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<byte[]>(type: "varbinary(32)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Latin1_General_100_BIN2"),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AcceptedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_Invitations_Version")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.UniqueConstraint("AK_Invitations_OrganizationId_Id", x => new { x.OrganizationId, x.Id });
                    table.CheckConstraint("CK_Invitations_Acceptance", "([Status] = N'accepted' AND [AcceptedByUserId] IS NOT NULL) OR ([Status] <> N'accepted' AND [AcceptedByUserId] IS NULL)");
                    table.CheckConstraint("CK_Invitations_NormalizedEmail", "DATALENGTH([NormalizedEmail]) BETWEEN 2 AND 1281 AND SUBSTRING([NormalizedEmail], DATALENGTH([NormalizedEmail]), 1) = 0x01");
                    table.CheckConstraint("CK_Invitations_Role", "[RoleCode] <> N'Owner' AND DATALENGTH([RoleCode]) = DATALENGTH(RTRIM([RoleCode]))");
                    table.CheckConstraint("CK_Invitations_Status", "[Status] IN (N'pending', N'accepted', N'revoked', N'expired') AND DATALENGTH([Status]) = DATALENGTH(RTRIM([Status]))");
                    table.CheckConstraint("CK_Invitations_TokenHash", "DATALENGTH([TokenHash]) = 32");
                    table.ForeignKey(
                        name: "FK_Invitations_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_Roles_RoleCode",
                        column: x => x.RoleCode,
                        principalTable: "Roles",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_Users_AcceptedByUserId",
                        column: x => x.AcceptedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Invitations_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Memberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoleCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Latin1_General_100_BIN2"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantDisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L)
                        .Annotation("Relational:DefaultConstraintName", "DF_Memberships_Version")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memberships", x => x.Id);
                    table.CheckConstraint("CK_Memberships_RoleCode", "DATALENGTH([RoleCode]) = DATALENGTH(RTRIM([RoleCode]))");
                    table.CheckConstraint("CK_Memberships_TenantDisplayName", "[TenantDisplayName] IS NULL OR LTRIM(RTRIM([TenantDisplayName])) <> N''");
                    table.ForeignKey(
                        name: "FK_Memberships_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Memberships_Roles_RoleCode",
                        column: x => x.RoleCode,
                        principalTable: "Roles",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Memberships_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutboxSecrets",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    InvitationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Nonce = table.Column<byte[]>(type: "varbinary(12)", nullable: false),
                    Ciphertext = table.Column<byte[]>(type: "varbinary(32)", nullable: false),
                    Tag = table.Column<byte[]>(type: "varbinary(16)", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DeliveryStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, defaultValue: "pending", collation: "Latin1_General_100_BIN2")
                        .Annotation("Relational:DefaultConstraintName", "DF_OutboxSecrets_DeliveryStatus"),
                    DeliveryAttempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                        .Annotation("Relational:DefaultConstraintName", "DF_OutboxSecrets_DeliveryAttempts"),
                    DeliveryAvailableAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()")
                        .Annotation("Relational:DefaultConstraintName", "DF_OutboxSecrets_DeliveryAvailableAt"),
                    DeliveryLeaseOwner = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Latin1_General_100_BIN2"),
                    DeliveryLeaseUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeliveryLastError = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxSecrets", x => x.MessageId);
                    table.CheckConstraint("CK_OutboxSecrets_Ciphertext", "DATALENGTH([Ciphertext]) = 32");
                    table.CheckConstraint("CK_OutboxSecrets_DeliveryLease", "([DeliveryStatus] = N'processing' AND [DeliveryLeaseOwner] IS NOT NULL AND [DeliveryLeaseOwner] <> N'' AND [DeliveryLeaseUntil] IS NOT NULL) OR ([DeliveryStatus] <> N'processing' AND [DeliveryLeaseOwner] IS NULL AND [DeliveryLeaseUntil] IS NULL)");
                    table.CheckConstraint("CK_OutboxSecrets_DeliveryStatus", "[DeliveryStatus] IN (N'pending', N'processing', N'failed') AND DATALENGTH([DeliveryStatus]) = DATALENGTH(RTRIM([DeliveryStatus])) AND [DeliveryAttempts] >= 0");
                    table.CheckConstraint("CK_OutboxSecrets_KeyVersion", "LTRIM(RTRIM([KeyVersion])) <> N''");
                    table.CheckConstraint("CK_OutboxSecrets_Nonce", "DATALENGTH([Nonce]) = 12");
                    table.CheckConstraint("CK_OutboxSecrets_Tag", "DATALENGTH([Tag]) = 16");
                    table.ForeignKey(
                        name: "FK_OutboxSecrets_Invitations_OrganizationId_InvitationId",
                        columns: x => new { x.OrganizationId, x.InvitationId },
                        principalTable: "Invitations",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Code" },
                values: new object[,]
                {
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), "user.read" },
                    { new Guid("8792bffe-ded3-8abd-737d-910ee2c87871"), "user.delete" },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), "membership.read" },
                    { new Guid("bf34f2a4-ccc4-241a-1b1e-c1d608569a44"), "membership.write" },
                    { new Guid("c453f89f-bdb5-8639-5190-6747d06a6eb8"), "invitation.write" },
                    { new Guid("d4e76e31-36db-4faf-4a39-00c113f27e6f"), "user.write" },
                    { new Guid("d5d73ec4-943d-9407-610e-7568b50b7421"), "audit.read" },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), "organization.read" },
                    { new Guid("e76d1841-e686-c1bc-0977-566e5ae05267"), "organization.write" },
                    { new Guid("edafd09a-fa1d-9de5-d063-93d01426fa1e"), "invitation.read" }
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Id", "Code" },
                values: new object[,]
                {
                    { new Guid("5e86aba0-d9e2-6848-a6c7-925290ee2dea"), "Manager" },
                    { new Guid("b597c5df-2221-1480-66c7-01df3764246c"), "ReadOnly" },
                    { new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438"), "Owner" },
                    { new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35"), "Admin" },
                    { new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07"), "User" }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionId", "RoleId" },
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
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("8792bffe-ded3-8abd-737d-910ee2c87871"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("bf34f2a4-ccc4-241a-1b1e-c1d608569a44"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("c453f89f-bdb5-8639-5190-6747d06a6eb8"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("d4e76e31-36db-4faf-4a39-00c113f27e6f"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("d5d73ec4-943d-9407-610e-7568b50b7421"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("e76d1841-e686-c1bc-0977-566e5ae05267"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("edafd09a-fa1d-9de5-d063-93d01426fa1e"), new Guid("c2b277c1-e1a9-2601-a172-101ac5ac5438") },
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("8792bffe-ded3-8abd-737d-910ee2c87871"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("bf34f2a4-ccc4-241a-1b1e-c1d608569a44"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("c453f89f-bdb5-8639-5190-6747d06a6eb8"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("d4e76e31-36db-4faf-4a39-00c113f27e6f"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("d5d73ec4-943d-9407-610e-7568b50b7421"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("e76d1841-e686-c1bc-0977-566e5ae05267"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("edafd09a-fa1d-9de5-d063-93d01426fa1e"), new Guid("cedc332b-1f4e-c84b-fd73-8488758b7c35") },
                    { new Guid("2e962f47-d5e8-4fa6-aa9c-a668e74d0539"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") },
                    { new Guid("a9271828-dde1-f8a9-e6d5-9347ecafba02"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") },
                    { new Guid("dbca1786-42bd-0e69-5a95-4b7cc0d322c6"), new Guid("d9973f58-d8bc-f9e4-352b-8dacecadfe07") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditRecords_ActorType_ActorId_OccurredAt",
                table: "AuditRecords",
                columns: new[] { "ActorType", "ActorId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditRecords_OrganizationId_OccurredAt",
                table: "AuditRecords",
                columns: new[] { "OrganizationId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIdentities_Issuer_Subject",
                table: "ExternalIdentities",
                columns: new[] { "Issuer", "Subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIdentities_UserId",
                table: "ExternalIdentities",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyRecords_ExpiresAt",
                table: "IdempotencyRecords",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyRecords_PrincipalHash_Operation_Key",
                table: "IdempotencyRecords",
                columns: new[] { "PrincipalHash", "Operation", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_AcceptedByUserId",
                table: "Invitations",
                column: "AcceptedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_CreatedByUserId",
                table: "Invitations",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_ExpiresAt_OrganizationId",
                table: "Invitations",
                columns: new[] { "ExpiresAt", "OrganizationId" },
                filter: "[Status] = N'pending'");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_OrganizationId_NormalizedEmail",
                table: "Invitations",
                columns: new[] { "OrganizationId", "NormalizedEmail" },
                unique: true,
                filter: "[Status] = N'pending'");

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_RoleCode",
                table: "Invitations",
                column: "RoleCode");

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_OrganizationId_RoleCode",
                table: "Memberships",
                columns: new[] { "OrganizationId", "RoleCode" });

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_OrganizationId_UserId",
                table: "Memberships",
                columns: new[] { "OrganizationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_RoleCode",
                table: "Memberships",
                column: "RoleCode");

            migrationBuilder.CreateIndex(
                name: "IX_Memberships_UserId_OrganizationId",
                table: "Memberships",
                columns: new[] { "UserId", "OrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_OwnerUserId",
                table: "Organizations",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxSecrets_DeliveryStatus_DeliveryAvailableAt",
                table: "OutboxSecrets",
                columns: new[] { "DeliveryStatus", "DeliveryAvailableAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxSecrets_ExpiresAt",
                table: "OutboxSecrets",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxSecrets_OrganizationId_InvitationId",
                table: "OutboxSecrets",
                columns: new[] { "OrganizationId", "InvitationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Permissions_Code",
                table: "Permissions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_PermissionId",
                table: "RolePermissions",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_NormalizedEmail",
                table: "Users",
                column: "NormalizedEmail");

            DatabaseOperationsSql.Apply(migrationBuilder);
            OperatorOperationsSql.Apply(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER ROLE CoreRuntime DROP MEMBER ApiRuntime;
                DROP ROLE ApiRuntime;
                DROP ROLE WorkerRuntime;
                DROP ROLE ProviderLogRuntime;
                DROP ROLE CoreRuntime;
                DROP TRIGGER dbo.TR_AuditRecords_AppendOnly;
                DROP PROCEDURE dbo.usp_GetProviderCheckpointHealth;
                DROP PROCEDURE dbo.usp_GetAuditHealth;
                DROP PROCEDURE dbo.usp_ReplayFailedInvitationDelivery;
                DROP PROCEDURE dbo.usp_ReplayProviderLogs;
                DROP PROCEDURE dbo.usp_ReconcileProviderReceipts;
                DROP TYPE dbo.ProviderEventIds;
                DROP PROCEDURE dbo.usp_CreateUserAndOrganization;
                DROP PROCEDURE dbo.usp_CreateOrganization;
                DROP PROCEDURE dbo.usp_CreateUserAndMembership;
                DROP PROCEDURE dbo.usp_UpdateOrganization;
                DROP PROCEDURE dbo.usp_UpdateTenantDisplayName;
                DROP PROCEDURE dbo.usp_AddMembership;
                DROP PROCEDURE dbo.usp_ChangeMembershipRole;
                DROP PROCEDURE dbo.usp_RemoveMembership;
                DROP PROCEDURE dbo.usp_TransferOwnership;
                DROP PROCEDURE dbo.usp_ValidateMemberRole;
                DROP PROCEDURE dbo.usp_LockCore;
                """);

            migrationBuilder.DropTable(
                name: "AuditRecords");

            migrationBuilder.DropTable(
                name: "ExternalIdentities");

            migrationBuilder.DropTable(
                name: "IdempotencyRecords");

            migrationBuilder.DropTable(
                name: "Memberships");

            migrationBuilder.DropTable(
                name: "OutboxSecrets");

            migrationBuilder.DropTable(
                name: "ProviderEventReceipts");

            migrationBuilder.DropTable(
                name: "ProviderIngestionCheckpoints");

            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "Invitations");

            migrationBuilder.DropTable(
                name: "Permissions");

            migrationBuilder.DropTable(
                name: "Organizations");

            migrationBuilder.DropTable(
                name: "Roles");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
