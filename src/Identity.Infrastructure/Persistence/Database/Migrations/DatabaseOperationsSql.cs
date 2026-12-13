using Microsoft.EntityFrameworkCore.Migrations;

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs foundational mutation procedures, invariant checks, and append-only audit protection.</summary>
internal static class DatabaseOperationsSql
{
    /// <summary>The expected SQL definition of the append-only audit trigger.</summary>
    internal const string AuditTriggerDefinition = "CREATE TRIGGER dbo.TR_AuditRecords_AppendOnly ON dbo.AuditRecords INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51009, 'Audit records are append-only.', 1; END";

    /// <summary>Validates existing invariants and installs the foundational database operations.</summary>
    /// <param name="migration">The migration builder receiving the SQL operations.</param>
    public static void Apply(MigrationBuilder migration)
    {
        migration.Sql("""
            IF EXISTS (SELECT 1 FROM dbo.Users u WHERE NOT EXISTS
                (SELECT 1 FROM dbo.Memberships m WHERE m.UserId = u.Id))
                THROW 51008, 'Existing users must have a membership before installing foundation operations.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Organizations o WHERE
                NOT EXISTS (SELECT 1 FROM dbo.Memberships m WHERE m.OrganizationId = o.Id
                    AND m.UserId = o.OwnerUserId AND m.RoleCode = N'Owner' AND m.IsActive = 1)
                OR EXISTS (SELECT 1 FROM dbo.Memberships m WHERE m.OrganizationId = o.Id
                    AND m.RoleCode = N'Owner' AND (m.UserId <> o.OwnerUserId OR m.IsActive = 0)))
                THROW 51008, 'Existing organizations must have exactly one active designated owner.', 1;
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_UpdateOrganization
                @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @Name nvarchar(max), @Archive bit
            """, """
            IF @OrganizationId IS NULL OR @ExpectedVersion IS NULL OR @Archive IS NULL
                OR (@Archive = 0 AND (@Name IS NULL OR DATALENGTH(@Name) > 400))
                THROW 51001, 'Invalid organization update parameters.', 1;
            UPDATE dbo.Organizations SET Name = CASE WHEN @Archive = 1 THEN Name ELSE @Name END,
                Status = CASE WHEN @Archive = 1 THEN N'archived' ELSE Status END, Version = Version + 1
                WHERE Id = @OrganizationId AND Status = N'active' AND Version = @ExpectedVersion;
            IF @@ROWCOUNT <> 1 THROW 51002, 'Organization state changed.', 1;
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_UpdateTenantDisplayName
                @OrganizationId uniqueidentifier, @UserId uniqueidentifier, @ExpectedVersion bigint, @DisplayName nvarchar(max)
            """, """
            IF @OrganizationId IS NULL OR @UserId IS NULL OR @ExpectedVersion IS NULL
                OR @DisplayName IS NULL OR DATALENGTH(@DisplayName) > 400
                THROW 51001, 'Invalid tenant display name parameters.', 1;
            UPDATE dbo.Memberships SET TenantDisplayName = @DisplayName, Version = Version + 1
                WHERE OrganizationId = @OrganizationId AND UserId = @UserId AND IsActive = 1 AND Version = @ExpectedVersion;
            IF @@ROWCOUNT <> 1 THROW 51002, 'Membership state changed.', 1;
            """);

        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_LockCore
            AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions WHERE session_id = @@SPID AND transaction_isolation_level = 5)
                    THROW 51007, 'Snapshot isolation is not supported for foundation mutations.', 1;
                DECLARE @result int;
                -- Acquire the legacy lock first for compatibility with older application versions.
                EXEC @result = sys.sp_getapplock
                    @Resource = N'Auth.Database.Core', @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
                IF @result < 0 THROW 51000, 'Could not acquire the foundation mutation lock.', 1;
                EXEC @result = sys.sp_getapplock
                    @Resource = N'Identity.Database.Core', @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction', @LockTimeout = 30000, @DbPrincipal = 'public';
                IF @result < 0 THROW 51000, 'Could not acquire the foundation mutation lock.', 1;
            END
            """);

        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_GetAuditHealth @definition nvarchar(max)
            WITH EXECUTE AS OWNER
            AS
            BEGIN
                SET NOCOUNT ON;
                SELECT CONVERT(bit, CASE WHEN EXISTS (
                    SELECT 1 FROM sys.triggers AS t WHERE t.object_id = OBJECT_ID(N'dbo.TR_AuditRecords_AppendOnly')
                        AND t.parent_id = OBJECT_ID(N'dbo.AuditRecords') AND t.is_disabled = 0 AND t.is_instead_of_trigger = 1
                        AND EXISTS (SELECT 1 FROM sys.trigger_events WHERE object_id = t.object_id AND type_desc = N'UPDATE')
                        AND EXISTS (SELECT 1 FROM sys.trigger_events WHERE object_id = t.object_id AND type_desc = N'DELETE')
                ) THEN 1 ELSE 0 END),
                CONVERT(bit, CASE WHEN OBJECT_DEFINITION(OBJECT_ID(N'dbo.TR_AuditRecords_AppendOnly')) COLLATE Latin1_General_100_BIN2 = @definition
                    AND DATALENGTH(OBJECT_DEFINITION(OBJECT_ID(N'dbo.TR_AuditRecords_AppendOnly'))) = DATALENGTH(@definition) THEN 1 ELSE 0 END),
                CASE WHEN OBJECT_ID(N'dbo.AuditRecords') IS NULL THEN NULL ELSE
                    (SELECT COALESCE(SUM(CONVERT(bigint, used_page_count)) * 8192, 0) FROM sys.dm_db_partition_stats
                     WHERE object_id = OBJECT_ID(N'dbo.AuditRecords')) END;
            END
            """);

        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_GetProviderCheckpointHealth
            WITH EXECUTE AS OWNER
            AS
            BEGIN
                SET NOCOUNT ON;
                SELECT COUNT_BIG(*) AS checkpoint_count, COUNT_BIG(CASE WHEN UpdatedAt > SYSUTCDATETIME() THEN 1 END) AS future_count,
                    COALESCE(CONVERT(float, DATEDIFF_BIG(microsecond, MIN(UpdatedAt), SYSUTCDATETIME())) / 1000000.0, 0) AS oldest_age_seconds
                FROM dbo.ProviderIngestionCheckpoints;
            END
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_CreateUserAndOrganization
                @UserId uniqueidentifier, @DisplayName nvarchar(max), @Email nvarchar(max),
                @NormalizedEmail nvarchar(max), @OrganizationId uniqueidentifier,
                @OrganizationName nvarchar(max), @MembershipId uniqueidentifier
            """, """
            IF @UserId IS NULL OR @OrganizationId IS NULL OR @MembershipId IS NULL
                OR @DisplayName IS NULL OR DATALENGTH(@DisplayName) > 400
                OR @Email IS NULL OR DATALENGTH(@Email) > 640
                OR @NormalizedEmail IS NULL OR DATALENGTH(@NormalizedEmail) > 640
                OR @OrganizationName IS NULL OR DATALENGTH(@OrganizationName) > 400
                THROW 51001, 'Invalid foundation creation parameters.', 1;
            INSERT dbo.Users (Id, Status, DisplayName, Email, NormalizedEmail)
                VALUES (@UserId, N'active', @DisplayName, @Email, @NormalizedEmail);
            INSERT dbo.Organizations (Id, Name, Status, OwnerUserId)
                VALUES (@OrganizationId, @OrganizationName, N'active', @UserId);
            INSERT dbo.Memberships (Id, OrganizationId, UserId, RoleCode, IsActive)
                VALUES (@MembershipId, @OrganizationId, @UserId, N'Owner', 1);
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_CreateOrganization
                @UserId uniqueidentifier, @OrganizationId uniqueidentifier,
                @OrganizationName nvarchar(max), @MembershipId uniqueidentifier
            """, """
            IF @UserId IS NULL OR @OrganizationId IS NULL OR @MembershipId IS NULL
                OR @OrganizationName IS NULL OR DATALENGTH(@OrganizationName) > 400
                OR NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @UserId AND Status = N'active')
                THROW 51001, 'Invalid foundation creation parameters.', 1;
            INSERT dbo.Organizations (Id, Name, Status, OwnerUserId)
                VALUES (@OrganizationId, @OrganizationName, N'active', @UserId);
            INSERT dbo.Memberships (Id, OrganizationId, UserId, RoleCode, IsActive)
                VALUES (@MembershipId, @OrganizationId, @UserId, N'Owner', 1);
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_CreateUserAndMembership
                @UserId uniqueidentifier, @DisplayName nvarchar(max), @Email nvarchar(max),
                @NormalizedEmail nvarchar(max), @OrganizationId uniqueidentifier,
                @MembershipId uniqueidentifier, @RoleCode nvarchar(max)
            """, """
            IF @UserId IS NULL OR @OrganizationId IS NULL OR @MembershipId IS NULL
                OR @DisplayName IS NULL OR DATALENGTH(@DisplayName) > 400
                OR @Email IS NULL OR DATALENGTH(@Email) > 640
                OR @NormalizedEmail IS NULL OR DATALENGTH(@NormalizedEmail) > 640
                THROW 51001, 'Invalid foundation creation parameters.', 1;
            EXEC dbo.usp_ValidateMemberRole @OrganizationId, @RoleCode;
            INSERT dbo.Users (Id, Status, DisplayName, Email, NormalizedEmail)
                VALUES (@UserId, N'active', @DisplayName, @Email, @NormalizedEmail);
            INSERT dbo.Memberships (Id, OrganizationId, UserId, RoleCode, IsActive)
                VALUES (@MembershipId, @OrganizationId, @UserId, @RoleCode, 1);
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_AddMembership
                @UserId uniqueidentifier, @OrganizationId uniqueidentifier,
                @MembershipId uniqueidentifier, @RoleCode nvarchar(max)
            """, """
            IF @UserId IS NULL OR @OrganizationId IS NULL OR @MembershipId IS NULL
                OR NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = @UserId AND Status = N'active')
                THROW 51001, 'Invalid foundation membership parameters.', 1;
            EXEC dbo.usp_ValidateMemberRole @OrganizationId, @RoleCode;
            INSERT dbo.Memberships (Id, OrganizationId, UserId, RoleCode, IsActive)
                VALUES (@MembershipId, @OrganizationId, @UserId, @RoleCode, 1);
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_ChangeMembershipRole
                @OrganizationId uniqueidentifier, @MembershipId uniqueidentifier,
                @ExpectedVersion bigint, @RoleCode nvarchar(max)
            """, """
            IF @OrganizationId IS NULL OR @MembershipId IS NULL OR @ExpectedVersion IS NULL
                THROW 51001, 'Invalid foundation membership parameters.', 1;
            EXEC dbo.usp_ValidateMemberRole @OrganizationId, @RoleCode;
            IF NOT EXISTS (SELECT 1 FROM dbo.Memberships WHERE Id = @MembershipId
                AND OrganizationId = @OrganizationId AND Version = @ExpectedVersion AND RoleCode <> N'Owner')
                THROW 51002, 'Membership is unavailable, protected, or its version has changed.', 1;
            UPDATE dbo.Memberships SET RoleCode = @RoleCode, Version = Version + 1
                WHERE Id = @MembershipId AND RoleCode <> @RoleCode COLLATE Latin1_General_100_BIN2;
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_RemoveMembership
                @OrganizationId uniqueidentifier, @MembershipId uniqueidentifier, @ExpectedVersion bigint
            """, """
            DECLARE @UserId uniqueidentifier;
            IF @OrganizationId IS NULL OR @MembershipId IS NULL OR @ExpectedVersion IS NULL
                THROW 51001, 'Invalid foundation membership parameters.', 1;
            SELECT @UserId = UserId FROM dbo.Memberships
                WHERE Id = @MembershipId AND OrganizationId = @OrganizationId AND Version = @ExpectedVersion;
            IF @UserId IS NULL
                THROW 51002, 'Membership is unavailable or its version has changed.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId AND OwnerUserId = @UserId)
                THROW 51003, 'The designated owner membership cannot be removed.', 1;
            IF (SELECT COUNT_BIG(*) FROM dbo.Memberships WHERE UserId = @UserId) <= 1
                THROW 51004, 'A registered user must retain a membership.', 1;
            DELETE dbo.Memberships WHERE Id = @MembershipId;
            """);

        CreateAtomicProcedure(migration, """
            dbo.usp_TransferOwnership
                @OrganizationId uniqueidentifier, @CurrentOwnerUserId uniqueidentifier,
                @TargetUserId uniqueidentifier, @ExpectedVersion bigint
            """, """
            IF @OrganizationId IS NULL OR @CurrentOwnerUserId IS NULL OR @TargetUserId IS NULL
                OR @ExpectedVersion IS NULL OR @CurrentOwnerUserId = @TargetUserId
                THROW 51001, 'Invalid foundation ownership parameters.', 1;
            IF NOT EXISTS (
                SELECT 1 FROM dbo.Organizations o
                JOIN dbo.Users u ON u.Id = o.OwnerUserId AND u.Status = N'active'
                JOIN dbo.Memberships m ON m.OrganizationId = o.Id AND m.UserId = o.OwnerUserId
                    AND m.RoleCode = N'Owner' AND m.IsActive = 1
                WHERE o.Id = @OrganizationId AND o.OwnerUserId = @CurrentOwnerUserId
                    AND o.Status = N'active' AND o.Version = @ExpectedVersion)
                THROW 51005, 'The organization or current owner is unavailable, or its version has changed.', 1;
            IF NOT EXISTS (
                SELECT 1 FROM dbo.Memberships m JOIN dbo.Users u ON u.Id = m.UserId
                WHERE m.OrganizationId = @OrganizationId AND m.UserId = @TargetUserId
                    AND m.IsActive = 1 AND u.Status = N'active' AND m.RoleCode <> N'Owner')
                THROW 51006, 'The proposed owner is not an active member.', 1;
            UPDATE dbo.Memberships SET RoleCode = N'Admin', Version = Version + 1
                WHERE OrganizationId = @OrganizationId AND UserId = @CurrentOwnerUserId;
            UPDATE dbo.Memberships SET RoleCode = N'Owner', Version = Version + 1
                WHERE OrganizationId = @OrganizationId AND UserId = @TargetUserId;
            UPDATE dbo.Organizations SET OwnerUserId = @TargetUserId, Version = Version + 1
                WHERE Id = @OrganizationId;
            """);

        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_ValidateMemberRole
                @OrganizationId uniqueidentifier, @RoleCode nvarchar(max)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @OrganizationId IS NULL OR @RoleCode IS NULL OR DATALENGTH(@RoleCode) > 128
                    OR DATALENGTH(@RoleCode) <> DATALENGTH(RTRIM(@RoleCode))
                    OR @RoleCode COLLATE Latin1_General_100_BIN2 = N'Owner'
                    OR NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE Code = @RoleCode COLLATE Latin1_General_100_BIN2)
                    OR NOT EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId AND Status = N'active')
                    THROW 51001, 'Invalid foundation role or organization.', 1;
            END
            """);

        migration.Sql($"EXEC(N'{AuditTriggerDefinition.Replace("'", "''", StringComparison.Ordinal)}');");
        foreach (var (table, trigger) in new[] { ("Roles", "TR_Roles_Protect"), ("Permissions", "TR_Permissions_Protect"), ("RolePermissions", "TR_RolePermissions_Protect") })
            migration.Sql($"EXEC(N'CREATE TRIGGER dbo.{trigger} ON dbo.{table} INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51010, ''Authorization catalog changes require a controlled migration.'', 1; END');");
        migration.Sql("""
            CREATE ROLE CoreRuntime AUTHORIZATION dbo;
            GRANT SELECT ON OBJECT::dbo.Users TO CoreRuntime;
            GRANT SELECT ON OBJECT::dbo.Organizations TO CoreRuntime;
            GRANT SELECT ON OBJECT::dbo.Memberships TO CoreRuntime;
            GRANT SELECT ON OBJECT::dbo.Roles TO CoreRuntime;
            DENY INSERT, UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON OBJECT::dbo.Users TO CoreRuntime;
            DENY INSERT, UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON OBJECT::dbo.Organizations TO CoreRuntime;
            DENY INSERT, UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON OBJECT::dbo.Memberships TO CoreRuntime;
            DENY INSERT, UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON OBJECT::dbo.Roles TO CoreRuntime;
            GRANT SELECT, INSERT ON OBJECT::dbo.AuditRecords TO CoreRuntime;
            DENY UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON OBJECT::dbo.AuditRecords TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_CreateUserAndOrganization TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_CreateOrganization TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_CreateUserAndMembership TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_UpdateOrganization TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_UpdateTenantDisplayName TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_AddMembership TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_ChangeMembershipRole TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_RemoveMembership TO CoreRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_TransferOwnership TO CoreRuntime;

            CREATE ROLE ApiRuntime AUTHORIZATION dbo;
            CREATE ROLE WorkerRuntime AUTHORIZATION dbo;
            CREATE ROLE ProviderLogRuntime AUTHORIZATION dbo;
            ALTER ROLE CoreRuntime ADD MEMBER ApiRuntime;
            GRANT SELECT ON dbo.Permissions TO ApiRuntime;
            GRANT SELECT ON dbo.RolePermissions TO ApiRuntime;
            GRANT SELECT, INSERT ON dbo.ExternalIdentities TO ApiRuntime;
            GRANT SELECT, INSERT ON dbo.IdempotencyRecords TO ApiRuntime;
            GRANT SELECT, INSERT, UPDATE ON dbo.Invitations TO ApiRuntime;
            GRANT SELECT, INSERT, DELETE ON dbo.OutboxSecrets TO ApiRuntime;

            GRANT SELECT ON dbo.Organizations TO WorkerRuntime;
            GRANT SELECT ON dbo.Invitations TO WorkerRuntime;
            GRANT UPDATE (Status, Version) ON dbo.Invitations TO WorkerRuntime;
            GRANT SELECT, DELETE ON dbo.OutboxSecrets TO WorkerRuntime;
            GRANT UPDATE (DeliveryStatus, DeliveryAttempts, DeliveryAvailableAt, DeliveryLeaseOwner, DeliveryLeaseUntil, DeliveryLastError) ON dbo.OutboxSecrets TO WorkerRuntime;
            GRANT SELECT, DELETE ON dbo.IdempotencyRecords TO WorkerRuntime;
            GRANT INSERT ON dbo.AuditRecords TO WorkerRuntime;
            GRANT SELECT (Id) ON dbo.AuditRecords TO WorkerRuntime;
            DENY UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON dbo.AuditRecords TO WorkerRuntime;
            GRANT EXECUTE ON dbo.usp_GetProviderCheckpointHealth TO WorkerRuntime;
            GRANT EXECUTE ON dbo.usp_GetAuditHealth TO WorkerRuntime;

            GRANT SELECT, INSERT, UPDATE ON dbo.ProviderIngestionCheckpoints TO ProviderLogRuntime;
            GRANT SELECT, INSERT ON dbo.ProviderEventReceipts TO ProviderLogRuntime;
            GRANT SELECT (Issuer, Subject, UserId) ON dbo.ExternalIdentities TO ProviderLogRuntime;
            GRANT INSERT ON dbo.AuditRecords TO ProviderLogRuntime;
            GRANT SELECT (Id) ON dbo.AuditRecords TO ProviderLogRuntime;
            DENY UPDATE, DELETE, ALTER, TAKE OWNERSHIP ON dbo.AuditRecords TO ProviderLogRuntime;
            """);
    }

    private static void CreateAtomicProcedure(MigrationBuilder migration, string signature, string body)
    {
        CreateProcedure(migration, $"""
            CREATE PROCEDURE {signature}
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    {body}
                    COMMIT TRANSACTION;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
    }

    private static void CreateProcedure(MigrationBuilder migration, string sql)
        => migration.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
