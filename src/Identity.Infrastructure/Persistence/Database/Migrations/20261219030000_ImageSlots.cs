using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Creates bounded durable staging records for personal and organization images.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261219030000_ImageSlots")]
public sealed class ImageSlots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        CREATE TABLE dbo.UserImageSlots (
            UserId uniqueidentifier NOT NULL CONSTRAINT PK_UserImageSlots PRIMARY KEY,
            HasImage bit NOT NULL CONSTRAINT DF_UserImageSlots_HasImage DEFAULT 0,
            PendingOperationId uniqueidentifier NULL,
            PendingContent varbinary(max) NULL,
            CONSTRAINT FK_UserImageSlots_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(Id),
            CONSTRAINT CK_UserImageSlots_Pending CHECK (
                (PendingOperationId IS NULL AND PendingContent IS NULL)
                OR (PendingOperationId IS NOT NULL AND PendingOperationId <> CONVERT(uniqueidentifier, 0x0)
                    AND PendingContent IS NOT NULL AND DATALENGTH(PendingContent) <= 5000000)
            )
        );
        CREATE UNIQUE INDEX IX_UserImageSlots_PendingOperationId ON dbo.UserImageSlots(PendingOperationId)
            WHERE PendingOperationId IS NOT NULL;
        CREATE TABLE dbo.OrganizationImageSlots (
            OrganizationId uniqueidentifier NOT NULL CONSTRAINT PK_OrganizationImageSlots PRIMARY KEY,
            HasImage bit NOT NULL CONSTRAINT DF_OrganizationImageSlots_HasImage DEFAULT 0,
            PendingOperationId uniqueidentifier NULL,
            PendingContent varbinary(max) NULL,
            CONSTRAINT FK_OrganizationImageSlots_Organizations FOREIGN KEY (OrganizationId) REFERENCES dbo.Organizations(Id),
            CONSTRAINT CK_OrganizationImageSlots_Pending CHECK (
                (PendingOperationId IS NULL AND PendingContent IS NULL)
                OR (PendingOperationId IS NOT NULL AND PendingOperationId <> CONVERT(uniqueidentifier, 0x0)
                    AND PendingContent IS NOT NULL AND DATALENGTH(PendingContent) <= 5000000)
            )
        );
        CREATE UNIQUE INDEX IX_OrganizationImageSlots_PendingOperationId ON dbo.OrganizationImageSlots(PendingOperationId)
            WHERE PendingOperationId IS NOT NULL;
        CREATE TABLE dbo.OrganizationImagePurgeIntents (
            OrganizationId uniqueidentifier NOT NULL CONSTRAINT PK_OrganizationImagePurgeIntents PRIMARY KEY,
            OperationId uniqueidentifier NOT NULL CONSTRAINT AK_OrganizationImagePurgeIntents_OperationId UNIQUE,
            CONSTRAINT FK_OrganizationImagePurgeIntents_Organizations FOREIGN KEY (OrganizationId)
                REFERENCES dbo.Organizations(Id) ON DELETE CASCADE
        );
        """);
        UpdateRestoreProcedure(migrationBuilder, true);
        UpdateDeleteProcedure(migrationBuilder, true);

        var reservePurge = """
            CREATE PROCEDURE dbo.usp_ReserveOrganizationImagePurge
                @OrganizationId uniqueidentifier, @ExpectedVersion bigint, @OperationId uniqueidentifier,
                @Now datetimeoffset
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image purge requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @OrganizationId IS NULL OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId IS NULL OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        OR @ExpectedVersion IS NULL OR @Now IS NULL
                        OR @Now < CONVERT(datetimeoffset, '0001-01-31T00:00:00+00:00')
                        THROW 51301, 'Invalid image purge parameters.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents
                        WHERE OrganizationId = @OrganizationId OR OperationId = @OperationId)
                    BEGIN
                        IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents
                            WHERE OrganizationId = @OrganizationId AND OperationId = @OperationId)
                            THROW 51306, 'Image purge conflicts with an existing operation.', 1;
                        IF NOT EXISTS (SELECT 1 FROM dbo.Organizations WHERE Id = @OrganizationId
                            AND Status = N'archived' AND Version = @ExpectedVersion)
                            THROW 51306, 'Image purge conflicts with organization state.', 1;
                        COMMIT TRANSACTION;
                        SELECT 1;
                        RETURN;
                    END;
                    IF NOT EXISTS (SELECT 1 FROM dbo.Organizations
                        WHERE Id = @OrganizationId AND Status = N'archived' AND Version = @ExpectedVersion
                            AND ArchivedAt IS NOT NULL AND ArchivedAt <= DATEADD(day, -30, @Now)
                            AND ArchivedAt <= DATEADD(day, -30, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')))
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 0;
                        RETURN;
                    END;
                    INSERT dbo.OrganizationImagePurgeIntents (OrganizationId, OperationId)
                        VALUES (@OrganizationId, @OperationId);
                    COMMIT TRANSACTION;
                    SELECT 1;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{reservePurge.Replace("'", "''", StringComparison.Ordinal)}');");

        var checkPurge = """
            CREATE PROCEDURE dbo.usp_CheckOrganizationImagePurge
                @OrganizationId uniqueidentifier, @OperationId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image purge requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @OrganizationId IS NULL OR @OperationId IS NULL
                        OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51301, 'Invalid image purge parameters.', 1;
                    DECLARE @Reserved bit = CASE WHEN EXISTS (
                        SELECT 1 FROM dbo.OrganizationImagePurgeIntents i
                        JOIN dbo.Organizations o ON o.Id = i.OrganizationId
                        WHERE i.OrganizationId = @OrganizationId AND i.OperationId = @OperationId AND o.Status = N'archived'
                    ) THEN 1 ELSE 0 END;
                    COMMIT TRANSACTION;
                    SELECT @Reserved;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{checkPurge.Replace("'", "''", StringComparison.Ordinal)}');");
        var listPurgeIntents = """
            CREATE PROCEDURE dbo.usp_ListOrganizationImagePurgeIntents
            AS
            BEGIN
                SET NOCOUNT ON;
                SELECT i.OperationId, i.OrganizationId, o.Version
                    FROM dbo.OrganizationImagePurgeIntents i JOIN dbo.Organizations o ON o.Id = i.OrganizationId;
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{listPurgeIntents.Replace("'", "''", StringComparison.Ordinal)}');");
        migrationBuilder.Sql("""
            GRANT EXECUTE ON dbo.usp_ListOrganizationImagePurgeIntents TO OrganizationDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_ListOrganizationImagePurgeIntents TO OrganizationDeletionRecoveryRuntime;
            """);

        var finishPurge = """
            CREATE PROCEDURE dbo.usp_CompleteOrganizationImagePurge
                @OrganizationId uniqueidentifier, @OperationId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image purge requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @OrganizationId IS NULL OR @OperationId IS NULL
                        OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51301, 'Invalid image purge parameters.', 1;
                    IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents i
                        JOIN dbo.Organizations o ON o.Id = i.OrganizationId
                        WHERE i.OrganizationId = @OrganizationId AND i.OperationId = @OperationId AND o.Status = N'archived')
                        THROW 51306, 'Image purge intent is unavailable.', 1;
                    DELETE dbo.OrganizationImageSlots WHERE OrganizationId = @OrganizationId;
                    COMMIT TRANSACTION;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{finishPurge.Replace("'", "''", StringComparison.Ordinal)}');");

        foreach (var name in new[] { "Check", "Complete", "HasSlot" })
        {
            var invalid = name != "Check"
                ? "THROW 51306, 'Account image purge request is unavailable.', 1;"
                : "BEGIN COMMIT TRANSACTION; SELECT CONVERT(bit, 0); RETURN; END;";
            var result = name switch
            {
                "Complete" => "DELETE dbo.UserImageSlots WHERE UserId = @UserId; COMMIT TRANSACTION;",
                "HasSlot" => "DECLARE @HasSlot bit = CASE WHEN EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId) THEN 1 ELSE 0 END; COMMIT TRANSACTION; SELECT @HasSlot;",
                _ => "COMMIT TRANSACTION; SELECT CONVERT(bit, 1);"
            };
            var script = $$"""
                CREATE PROCEDURE dbo.usp_{{name}}UserImagePurge
                    @UserId uniqueidentifier, @OperationId uniqueidentifier
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF @@TRANCOUNT <> 0 THROW 51300, 'Image purge requires an independent transaction.', 1;
                    SET XACT_ABORT ON;
                    BEGIN TRY
                        BEGIN TRANSACTION;
                        EXEC dbo.usp_LockCore;
                        IF @UserId IS NULL OR @OperationId IS NULL
                            OR @UserId = CONVERT(uniqueidentifier, 0x0)
                            OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                            THROW 51301, 'Invalid image purge parameters.', 1;
                        IF NOT EXISTS (SELECT 1 FROM dbo.AccountDeletionRequests r
                            JOIN dbo.Users u ON u.Id = r.UserId
                            WHERE r.UserId = @UserId AND r.OperationId = @OperationId
                                AND r.Completed = 0 AND u.Status = N'disabled')
                            {{invalid}}
                        {{result}}
                    END TRY
                    BEGIN CATCH
                        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                        THROW;
                    END CATCH
                END
                """;
            migrationBuilder.Sql($"EXEC(N'{script.Replace("'", "''", StringComparison.Ordinal)}');");
        }
        migrationBuilder.Sql("""
            GRANT EXECUTE ON dbo.usp_ReserveOrganizationImagePurge TO OrganizationDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CheckOrganizationImagePurge TO OrganizationDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CompleteOrganizationImagePurge TO OrganizationDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CheckUserImagePurge TO AccountDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_CompleteUserImagePurge TO AccountDeletionRuntime;
            GRANT EXECUTE ON dbo.usp_HasSlotUserImagePurge TO AccountDeletionRuntime;
            """);

        var stageUser = """
            CREATE PROCEDURE dbo.usp_StageUserImage
                @Issuer varbinary(513), @Subject varbinary(513), @OperationId uniqueidentifier,
                @Content varbinary(max), @CorrelationId nvarchar(64)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image staging requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Issuer IS NULL OR @Subject IS NULL OR @OperationId IS NULL
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0) OR @Content IS NULL
                        OR DATALENGTH(@Content) > 5000000 OR @CorrelationId IS NULL OR LEN(@CorrelationId) = 0
                        THROW 51301, 'Invalid image staging parameters.', 1;

                    DECLARE @UserId uniqueidentifier;
                    SELECT @UserId = u.Id FROM dbo.Users u JOIN dbo.ExternalIdentities i ON i.UserId = u.Id
                        WHERE i.Issuer = @Issuer AND i.Subject = @Subject AND u.Status = N'active';
                    IF @UserId IS NULL
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 0 AS Result, CAST(NULL AS uniqueidentifier) AS UserId;
                        RETURN;
                    END;
                    IF EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId AND PendingOperationId IS NOT NULL)
                    BEGIN
                        IF EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId
                            AND PendingOperationId = @OperationId AND DATALENGTH(PendingContent) = DATALENGTH(@Content)
                            AND PendingContent = @Content)
                        BEGIN
                            COMMIT TRANSACTION;
                            SELECT 2 AS Result, @UserId AS UserId;
                            RETURN;
                        END;
                        IF EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId AND PendingOperationId = @OperationId)
                            THROW 51302, 'Image operation conflicts with staged content.', 1;
                        COMMIT TRANSACTION;
                        SELECT 1 AS Result, @UserId AS UserId;
                        RETURN;
                    END;
                    IF NOT EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId)
                        INSERT dbo.UserImageSlots (UserId) VALUES (@UserId);
                    UPDATE dbo.UserImageSlots SET PendingOperationId = @OperationId, PendingContent = @Content
                        WHERE UserId = @UserId;
                    INSERT dbo.AuditRecords (Id, ActorType, ActorId, SubjectUserId, Action, TargetType, TargetId, OccurredAt, CorrelationId)
                        VALUES (NEWID(), N'user', CONVERT(nvarchar(36), @UserId), @UserId,
                            CASE WHEN DATALENGTH(@Content) = 0 THEN N'user.photo_removed' ELSE N'user.photo_updated' END,
                            N'user', CONVERT(nvarchar(36), @UserId), SYSDATETIMEOFFSET(), @CorrelationId);
                    COMMIT TRANSACTION;
                    SELECT 2 AS Result, @UserId AS UserId;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{stageUser.Replace("'", "''", StringComparison.Ordinal)}');");

        var stageOrganization = """
            CREATE PROCEDURE dbo.usp_StageOrganizationImage
                @Issuer varbinary(513), @Subject varbinary(513), @OrganizationId uniqueidentifier,
                @ExpectedVersion bigint, @OperationId uniqueidentifier, @Content varbinary(max),
                @CorrelationId nvarchar(64)
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image staging requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Issuer IS NULL OR @Subject IS NULL OR @OrganizationId IS NULL
                        OR @OrganizationId = CONVERT(uniqueidentifier, 0x0) OR @OperationId IS NULL
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0) OR @ExpectedVersion IS NULL
                        OR @ExpectedVersion < 0 OR @Content IS NULL OR DATALENGTH(@Content) > 5000000
                        OR @CorrelationId IS NULL OR LEN(@CorrelationId) = 0
                        THROW 51301, 'Invalid image staging parameters.', 1;

                    DECLARE @UserId uniqueidentifier, @RoleCode nvarchar(64), @Version bigint, @Name nvarchar(200);
                    SELECT @UserId = u.Id, @RoleCode = m.RoleCode, @Version = o.Version, @Name = o.Name
                        FROM dbo.ExternalIdentities i JOIN dbo.Users u ON u.Id = i.UserId
                        JOIN dbo.Memberships m ON m.UserId = u.Id
                        JOIN dbo.Organizations o ON o.Id = m.OrganizationId
                        WHERE i.Issuer = @Issuer AND i.Subject = @Subject AND u.Status = N'active'
                            AND m.IsActive = 1 AND o.Id = @OrganizationId AND o.Status = N'active';
                    IF @UserId IS NULL
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 0 AS Result, CAST(NULL AS bigint) AS Version;
                        RETURN;
                    END;
                    IF NOT EXISTS (SELECT 1 FROM dbo.Roles r
                        JOIN dbo.RolePermissions rp ON rp.RoleId = r.Id
                        JOIN dbo.Permissions p ON p.Id = rp.PermissionId
                        WHERE r.Code = @RoleCode AND p.Code = N'organization.write')
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 1 AS Result, CAST(NULL AS bigint) AS Version;
                        RETURN;
                    END;
                    IF EXISTS (SELECT 1 FROM dbo.OrganizationImageSlots
                        WHERE OrganizationId = @OrganizationId AND PendingOperationId IS NOT NULL)
                    BEGIN
                        IF EXISTS (SELECT 1 FROM dbo.OrganizationImageSlots WHERE OrganizationId = @OrganizationId
                            AND PendingOperationId = @OperationId AND DATALENGTH(PendingContent) = DATALENGTH(@Content)
                            AND PendingContent = @Content)
                        BEGIN
                            COMMIT TRANSACTION;
                            SELECT 4 AS Result, @Version AS Version;
                            RETURN;
                        END;
                        IF EXISTS (SELECT 1 FROM dbo.OrganizationImageSlots
                            WHERE OrganizationId = @OrganizationId AND PendingOperationId = @OperationId)
                            THROW 51302, 'Image operation conflicts with staged content.', 1;
                        COMMIT TRANSACTION;
                        SELECT 3 AS Result, CAST(NULL AS bigint) AS Version;
                        RETURN;
                    END;
                    IF @Version <> @ExpectedVersion
                    BEGIN
                        COMMIT TRANSACTION;
                        SELECT 2 AS Result, CAST(NULL AS bigint) AS Version;
                        RETURN;
                    END;
                    IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationImageSlots WHERE OrganizationId = @OrganizationId)
                        INSERT dbo.OrganizationImageSlots (OrganizationId) VALUES (@OrganizationId);
                    UPDATE dbo.OrganizationImageSlots SET PendingOperationId = @OperationId, PendingContent = @Content
                        WHERE OrganizationId = @OrganizationId;
                    EXEC dbo.usp_UpdateOrganization @OrganizationId = @OrganizationId, @ExpectedVersion = @ExpectedVersion,
                        @Name = @Name, @Archive = 0, @Description = NULL, @UpdateDescription = 0;
                    INSERT dbo.AuditRecords (Id, OrganizationId, ActorType, ActorId, Action, TargetType, TargetId, OccurredAt, CorrelationId)
                        VALUES (NEWID(), @OrganizationId, N'user', CONVERT(nvarchar(36), @UserId),
                            CASE WHEN DATALENGTH(@Content) = 0 THEN N'organization.logo_removed' ELSE N'organization.logo_updated' END,
                            N'organization', CONVERT(nvarchar(36), @OrganizationId), SYSDATETIMEOFFSET(), @CorrelationId);
                    COMMIT TRANSACTION;
                    SELECT 4 AS Result, @Version + 1 AS Version;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{stageOrganization.Replace("'", "''", StringComparison.Ordinal)}');");

        var imageAccess = """
            CREATE PROCEDURE dbo.usp_CheckImageAccess
                @Issuer varbinary(513), @Subject varbinary(513), @Kind tinyint, @OrganizationId uniqueidentifier = NULL
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image access requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Issuer IS NULL OR @Subject IS NULL OR @Kind IS NULL OR @Kind NOT IN (0, 1)
                        OR (@Kind = 0 AND @OrganizationId IS NOT NULL)
                        OR (@Kind = 1 AND (@OrganizationId IS NULL OR @OrganizationId = CONVERT(uniqueidentifier, 0x0)))
                        THROW 51301, 'Invalid image access parameters.', 1;
                    DECLARE @OwnerId uniqueidentifier, @HasImage bit = 0, @Pending bit = 0;
                    IF @Kind = 0
                    BEGIN
                        SELECT @OwnerId = u.Id FROM dbo.Users u JOIN dbo.ExternalIdentities i ON i.UserId = u.Id
                            WHERE i.Issuer = @Issuer AND i.Subject = @Subject AND u.Status = N'active';
                        SELECT @HasImage = HasImage, @Pending = CASE WHEN PendingOperationId IS NULL THEN 0 ELSE 1 END
                            FROM dbo.UserImageSlots WHERE UserId = @OwnerId;
                    END
                    ELSE
                    BEGIN
                        SELECT @OwnerId = o.Id FROM dbo.ExternalIdentities i
                            JOIN dbo.Users u ON u.Id = i.UserId AND u.Status = N'active'
                            JOIN dbo.Memberships m ON m.UserId = u.Id AND m.IsActive = 1
                            JOIN dbo.Organizations o ON o.Id = m.OrganizationId AND o.Status = N'active'
                            WHERE i.Issuer = @Issuer AND i.Subject = @Subject AND o.Id = @OrganizationId;
                        SELECT @HasImage = HasImage, @Pending = CASE WHEN PendingOperationId IS NULL THEN 0 ELSE 1 END
                            FROM dbo.OrganizationImageSlots WHERE OrganizationId = @OwnerId;
                    END;
                    DECLARE @Result int = CASE WHEN @OwnerId IS NULL THEN 0 WHEN @Pending = 1 THEN 2
                        WHEN @HasImage = 1 THEN 3 ELSE 1 END;
                    COMMIT TRANSACTION;
                    SELECT @Result AS Result, @OwnerId AS OwnerId;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{imageAccess.Replace("'", "''", StringComparison.Ordinal)}');");

        var readPending = """
            CREATE PROCEDURE dbo.usp_ReadPendingImage
                @Kind tinyint, @OwnerId uniqueidentifier, @OperationId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Kind IS NULL OR @Kind NOT IN (0, 1) OR @OwnerId IS NULL
                        OR @OwnerId = CONVERT(uniqueidentifier, 0x0) OR @OperationId IS NULL
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51301, 'Invalid image recovery parameters.', 1;
                    DECLARE @Content varbinary(max);
                    IF @Kind = 0
                        SELECT @Content = s.PendingContent FROM dbo.UserImageSlots s JOIN dbo.Users u ON u.Id = s.UserId
                            WHERE s.UserId = @OwnerId AND s.PendingOperationId = @OperationId AND u.Status = N'active';
                    ELSE
                        SELECT @Content = s.PendingContent FROM dbo.OrganizationImageSlots s
                            JOIN dbo.Organizations o ON o.Id = s.OrganizationId
                            WHERE s.OrganizationId = @OwnerId AND s.PendingOperationId = @OperationId
                                AND o.Status IN (N'active', N'archived')
                                AND NOT EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents i
                                    WHERE i.OrganizationId = s.OrganizationId);
                    COMMIT TRANSACTION;
                    SELECT @Content AS Content;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{readPending.Replace("'", "''", StringComparison.Ordinal)}');");

        var complete = """
            CREATE PROCEDURE dbo.usp_CompleteImage
                @Kind tinyint, @OwnerId uniqueidentifier, @OperationId uniqueidentifier
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @@TRANCOUNT <> 0 THROW 51300, 'Image recovery requires an independent transaction.', 1;
                SET XACT_ABORT ON;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    EXEC dbo.usp_LockCore;
                    IF @Kind IS NULL OR @Kind NOT IN (0, 1) OR @OwnerId IS NULL
                        OR @OwnerId = CONVERT(uniqueidentifier, 0x0) OR @OperationId IS NULL
                        OR @OperationId = CONVERT(uniqueidentifier, 0x0)
                        THROW 51301, 'Invalid image recovery parameters.', 1;
                    IF @Kind = 0
                        UPDATE dbo.UserImageSlots SET HasImage = CASE WHEN DATALENGTH(PendingContent) > 0 THEN 1 ELSE 0 END,
                            PendingContent = NULL, PendingOperationId = NULL
                            WHERE UserId = @OwnerId AND PendingOperationId = @OperationId;
                    ELSE
                        UPDATE dbo.OrganizationImageSlots SET HasImage = CASE WHEN DATALENGTH(PendingContent) > 0 THEN 1 ELSE 0 END,
                            PendingContent = NULL, PendingOperationId = NULL
                            WHERE OrganizationId = @OwnerId AND PendingOperationId = @OperationId;
                    DECLARE @Updated bit = CASE WHEN @@ROWCOUNT = 1 THEN 1 ELSE 0 END;
                    COMMIT TRANSACTION;
                    SELECT @Updated AS Updated;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{complete.Replace("'", "''", StringComparison.Ordinal)}');");
        var listPending = """
            CREATE PROCEDURE dbo.usp_ListPendingImages
                @AfterKind tinyint = NULL, @AfterOwnerId uniqueidentifier = NULL, @Limit int
            AS
            BEGIN
                SET NOCOUNT ON;
                IF @Limit IS NULL OR @Limit NOT BETWEEN 1 AND 100
                    OR (@AfterKind IS NULL AND @AfterOwnerId IS NOT NULL)
                    OR (@AfterKind IS NOT NULL AND (@AfterKind NOT IN (0, 1) OR @AfterOwnerId IS NULL
                        OR @AfterOwnerId = CONVERT(uniqueidentifier, 0x0)))
                    THROW 51301, 'Invalid image recovery pagination.', 1;
                SELECT TOP (@Limit) Kind, OwnerId, OperationId FROM (
                    SELECT CONVERT(tinyint, 0) AS Kind, s.UserId AS OwnerId, s.PendingOperationId AS OperationId
                        FROM dbo.UserImageSlots s JOIN dbo.Users u ON u.Id = s.UserId
                        WHERE s.PendingOperationId IS NOT NULL AND u.Status = N'active'
                    UNION ALL
                    SELECT CONVERT(tinyint, 1), s.OrganizationId, s.PendingOperationId
                        FROM dbo.OrganizationImageSlots s JOIN dbo.Organizations o ON o.Id = s.OrganizationId
                        WHERE s.PendingOperationId IS NOT NULL AND o.Status IN (N'active', N'archived')
                            AND NOT EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents i
                                WHERE i.OrganizationId = s.OrganizationId)
                ) AS pending
                WHERE @AfterKind IS NULL OR Kind > @AfterKind OR (Kind = @AfterKind AND OwnerId > @AfterOwnerId)
                ORDER BY Kind, OwnerId;
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{listPending.Replace("'", "''", StringComparison.Ordinal)}');");
        migrationBuilder.Sql("""
            GRANT EXECUTE ON dbo.usp_StageUserImage TO ApiRuntime;
            GRANT EXECUTE ON dbo.usp_StageOrganizationImage TO ApiRuntime;
            GRANT EXECUTE ON dbo.usp_CheckImageAccess TO ApiRuntime;
            GRANT EXECUTE ON dbo.usp_ReadPendingImage TO ApiRuntime;
            GRANT EXECUTE ON dbo.usp_CompleteImage TO ApiRuntime;
            GRANT EXECUTE ON dbo.usp_ListPendingImages TO ApiRuntime;
            """);
        foreach (var procedure in new[] { "usp_CompleteAccountDeletion", "usp_CompleteAccountDeletionChecked" })
        {
            var script = $$"""
                DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{{procedure}}'));
                IF @definition IS NULL
                    THROW 51304, 'Required account deletion procedure is unavailable or unexpected.', 1;
                IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');
                IF LEFT(@definition, 15) <> N'ALTER PROCEDURE'
                    THROW 51304, 'Required account deletion procedure is unavailable or unexpected.', 1;
                IF CHARINDEX(N'DECLARE @Completed bit;', @definition) = 0
                    OR CHARINDEX(N'DECLARE @Completed bit;', @definition, CHARINDEX(N'DECLARE @Completed bit;', @definition) + 1) <> 0
                    THROW 51304, 'Unexpected account deletion procedure definition.', 1;
                SET @definition = REPLACE(@definition, N'DECLARE @Completed bit;',
                    N'IF EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId)
                        THROW 51303, ''Account image cleanup is required before deletion.'', 1;
                    DECLARE @Completed bit;');
                EXEC sys.sp_executesql @definition;
                """;
            migrationBuilder.Sql($"EXEC(N'{script.Replace("'", "''", StringComparison.Ordinal)}');");
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC dbo.usp_LockCore;
            IF EXISTS (SELECT 1 FROM dbo.UserImageSlots) OR EXISTS (SELECT 1 FROM dbo.OrganizationImageSlots)
                OR EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents)
                THROW 51305, 'Image slots require coordinated cleanup before rollback.', 1;
            DROP PROCEDURE dbo.usp_StageUserImage;
            DROP PROCEDURE dbo.usp_StageOrganizationImage;
            DROP PROCEDURE dbo.usp_CheckImageAccess;
            DROP PROCEDURE dbo.usp_ReadPendingImage;
            DROP PROCEDURE dbo.usp_CompleteImage;
            DROP PROCEDURE dbo.usp_ListPendingImages;
            DROP PROCEDURE dbo.usp_ReserveOrganizationImagePurge;
            DROP PROCEDURE dbo.usp_CheckOrganizationImagePurge;
            DROP PROCEDURE dbo.usp_ListOrganizationImagePurgeIntents;
            DROP PROCEDURE dbo.usp_CompleteOrganizationImagePurge;
            DROP PROCEDURE dbo.usp_CheckUserImagePurge;
            DROP PROCEDURE dbo.usp_CompleteUserImagePurge;
            DROP PROCEDURE dbo.usp_HasSlotUserImagePurge;
            """);
        UpdateRestoreProcedure(migrationBuilder, false);
        UpdateDeleteProcedure(migrationBuilder, false);
        foreach (var procedure in new[] { "usp_CompleteAccountDeletion", "usp_CompleteAccountDeletionChecked" })
        {
            var script = $$"""
                DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{{procedure}}'));
                IF @definition IS NULL THROW 51304, 'Required account deletion procedure is unavailable.', 1;
                IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');
                IF LEFT(@definition, 15) <> N'ALTER PROCEDURE'
                    THROW 51304, 'Unexpected account deletion procedure definition.', 1;
                DECLARE @barrier nvarchar(max) = N'IF EXISTS (SELECT 1 FROM dbo.UserImageSlots WHERE UserId = @UserId)
                        THROW 51303, ''Account image cleanup is required before deletion.'', 1;
                    DECLARE @Completed bit;';
                IF CHARINDEX(@barrier, @definition) = 0 OR CHARINDEX(@barrier, @definition, CHARINDEX(@barrier, @definition) + 1) <> 0
                    THROW 51304, 'Unexpected account deletion procedure definition.', 1;
                SET @definition = REPLACE(@definition, @barrier, N'DECLARE @Completed bit;');
                EXEC sys.sp_executesql @definition;
                """;
            migrationBuilder.Sql($"EXEC(N'{script.Replace("'", "''", StringComparison.Ordinal)}');");
        }
        migrationBuilder.Sql("DROP TABLE dbo.OrganizationImagePurgeIntents; DROP TABLE dbo.OrganizationImageSlots; DROP TABLE dbo.UserImageSlots;");
    }

    private static void UpdateRestoreProcedure(MigrationBuilder migrationBuilder, bool blockPurge)
    {
        var oldText = blockPurge ? "EXEC dbo.usp_LockCore;" : """
            EXEC dbo.usp_LockCore;
                        IF EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents WHERE OrganizationId = @OrganizationId)
                            THROW 51306, 'Organization purge is in progress.', 1;
            """;
        var newText = blockPurge ? """
            EXEC dbo.usp_LockCore;
                        IF EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents WHERE OrganizationId = @OrganizationId)
                            THROW 51306, 'Organization purge is in progress.', 1;
            """ : "EXEC dbo.usp_LockCore;";
        var script = $$"""
            DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_RestoreOrganization'));
            IF @definition IS NULL THROW 51304, 'Required organization restore procedure is unavailable.', 1;
            IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');
            IF LEFT(@definition, 15) <> N'ALTER PROCEDURE'
                THROW 51304, 'Unexpected organization restore procedure definition.', 1;
            DECLARE @old nvarchar(max) = N'{{oldText.Replace("'", "''", StringComparison.Ordinal)}}';
            IF CHARINDEX(@old, @definition) = 0 OR CHARINDEX(@old, @definition, CHARINDEX(@old, @definition) + 1) <> 0
                THROW 51304, 'Unexpected organization restore procedure definition.', 1;
            SET @definition = REPLACE(@definition, @old, N'{{newText.Replace("'", "''", StringComparison.Ordinal)}}');
            EXEC sys.sp_executesql @definition;
            """;
        migrationBuilder.Sql($"EXEC(N'{script.Replace("'", "''", StringComparison.Ordinal)}');");
    }

    private static void UpdateDeleteProcedure(MigrationBuilder migrationBuilder, bool blockConflicts)
    {
        const string anchor = "DELETE dbo.OutboxSecrets WHERE OrganizationId = @OrganizationId;";
        const string guarded = """
            IF EXISTS (SELECT 1 FROM dbo.OrganizationImagePurgeIntents
                            WHERE OrganizationId = @OrganizationId AND OperationId <> @OperationId)
                            THROW 51306, 'Organization image purge conflicts with deletion.', 1;
                        DELETE dbo.OutboxSecrets WHERE OrganizationId = @OrganizationId;
            """;
        var oldText = blockConflicts ? anchor : guarded;
        var newText = blockConflicts ? guarded : anchor;
        var script = $$"""
            DECLARE @definition nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_DeleteArchivedOrganization'));
            IF @definition IS NULL THROW 51304, 'Required organization deletion procedure is unavailable.', 1;
            IF LEFT(@definition, 16) = N'CREATE PROCEDURE' SET @definition = STUFF(@definition, 1, 6, N'ALTER');
            IF LEFT(@definition, 15) <> N'ALTER PROCEDURE'
                THROW 51304, 'Unexpected organization deletion procedure definition.', 1;
            DECLARE @old nvarchar(max) = N'{{oldText.Replace("'", "''", StringComparison.Ordinal)}}';
            IF CHARINDEX(@old, @definition) = 0 OR CHARINDEX(@old, @definition, CHARINDEX(@old, @definition) + 1) <> 0
                THROW 51304, 'Unexpected organization deletion procedure definition.', 1;
            SET @definition = REPLACE(@definition, @old, N'{{newText.Replace("'", "''", StringComparison.Ordinal)}}');
            EXEC sys.sp_executesql @definition;
            """;
        migrationBuilder.Sql($"EXEC(N'{script.Replace("'", "''", StringComparison.Ordinal)}');");
    }
}
