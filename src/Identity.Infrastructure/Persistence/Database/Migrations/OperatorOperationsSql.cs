using Microsoft.EntityFrameworkCore.Migrations;

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs restricted operator procedures for delivery replay and provider checkpoint recovery.</summary>
internal static class OperatorOperationsSql
{
    /// <summary>Installs the provider event identifier table type and audited operator procedures.</summary>
    /// <param name="migration">The migration builder receiving the SQL operations.</param>
    public static void Apply(MigrationBuilder migration)
    {
        migration.Sql("CREATE TYPE dbo.ProviderEventIds AS TABLE (EventId nvarchar(256) NOT NULL);");
        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_ReplayFailedInvitationDelivery
                @OrganizationId uniqueidentifier, @ResourceId uniqueidentifier, @Kind nvarchar(max), @Reason nvarchar(max)
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                IF @OrganizationId IS NULL OR @ResourceId IS NULL OR @Kind IS NULL OR @Kind COLLATE Latin1_General_100_BIN2 <> N'invitation'
                    OR DATALENGTH(@Kind) <> DATALENGTH(N'invitation') OR @Reason IS NULL OR LTRIM(RTRIM(@Reason)) = N'' OR DATALENGTH(@Reason) > 2000
                    THROW 51020, 'Invalid replay request.', 1;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    DECLARE @organizationStatus nvarchar(16), @auditOrganization uniqueidentifier, @status nvarchar(16),
                        @attempts int, @invitationStatus nvarchar(16), @invitationExpires datetimeoffset, @secretExpires datetimeoffset,
                        @replayed bit = 0;
                    SELECT @organizationStatus = Status, @auditOrganization = Id FROM dbo.Organizations WITH (UPDLOCK, HOLDLOCK) WHERE Id = @OrganizationId;
                    IF @auditOrganization IS NOT NULL
                    BEGIN
                        SELECT @status = s.DeliveryStatus, @attempts = s.DeliveryAttempts, @invitationStatus = i.Status,
                            @invitationExpires = i.ExpiresAt, @secretExpires = s.ExpiresAt
                        FROM dbo.OutboxSecrets AS s WITH (UPDLOCK, HOLDLOCK)
                        JOIN dbo.Invitations AS i ON i.Id = s.InvitationId AND i.OrganizationId = s.OrganizationId
                        WHERE s.MessageId = @ResourceId AND s.OrganizationId = @OrganizationId;
                        IF @status = N'failed' AND @organizationStatus = N'active' AND @invitationStatus = N'pending'
                            AND @invitationExpires > SYSUTCDATETIME() AND @secretExpires > SYSUTCDATETIME()
                        BEGIN
                            UPDATE dbo.OutboxSecrets SET DeliveryStatus = N'pending', DeliveryAttempts = 0,
                                DeliveryAvailableAt = SYSUTCDATETIME(), DeliveryLeaseOwner = NULL, DeliveryLeaseUntil = NULL,
                                DeliveryLastError = NULL WHERE MessageId = @ResourceId;
                            SET @replayed = 1;
                        END
                    END
                    DECLARE @after nvarchar(max) = (SELECT @replayed AS replayed, @attempts AS previousAttempts FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES);
                    INSERT dbo.AuditRecords (Id, OrganizationId, ActorType, ActorId, Action, TargetType, TargetId, OccurredAt, Reason, AfterJson, CorrelationId)
                        VALUES (NEWID(), @auditOrganization, N'operator', USER_NAME(), N'outbox.replay_requested', N'invitation',
                            CONVERT(nvarchar(36), @ResourceId), SYSDATETIMEOFFSET(), @Reason, @after, N'operator-replay');
                    COMMIT TRANSACTION;
                    SELECT @replayed AS Replayed;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_ReplayProviderLogs
                @Issuer nvarchar(max), @EventId nvarchar(max), @ExpectedVersion bigint, @Reason nvarchar(max)
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                DECLARE @issuerUtf8 varbinary(max) = CONVERT(varbinary(max), CONVERT(varchar(max), @Issuer COLLATE Latin1_General_100_BIN2_UTF8));
                DECLARE @issuerKey varbinary(max) = @issuerUtf8 + 0x01;
                DECLARE @eventKey varbinary(max) = CONVERT(varbinary(max), CONVERT(varchar(max), @EventId COLLATE Latin1_General_100_BIN2_UTF8)) + 0x01;
                IF @Issuer IS NULL OR LTRIM(RTRIM(@Issuer)) = N'' OR DATALENGTH(@issuerUtf8) > 512
                    OR @EventId IS NULL OR @EventId = N'' OR DATALENGTH(@eventKey) > 257 OR @EventId COLLATE Latin1_General_100_BIN2 LIKE N'%[^A-Za-z0-9_-]%'
                    OR @ExpectedVersion IS NULL OR @ExpectedVersion < 0 OR @Reason IS NULL OR LTRIM(RTRIM(@Reason)) = N'' OR DATALENGTH(@Reason) > 2000
                    THROW 51021, 'Invalid provider log replay request.', 1;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    DECLARE @currentVersion bigint, @replayed bit = 0;
                    SELECT @currentVersion = Version FROM dbo.ProviderIngestionCheckpoints WITH (UPDLOCK, HOLDLOCK) WHERE Issuer = @issuerKey;
                    IF @currentVersion = @ExpectedVersion AND EXISTS (SELECT 1 FROM dbo.ProviderEventReceipts WHERE Issuer = @issuerKey AND EventId = @eventKey)
                    BEGIN
                        UPDATE dbo.ProviderIngestionCheckpoints SET NextUrl = @Issuer + N'api/v2/logs?from=' + @EventId + N'&take=100', Version = Version + 1
                            WHERE Issuer = @issuerKey;
                        SET @replayed = 1;
                    END
                    DECLARE @before nvarchar(max) = (SELECT @currentVersion AS version FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES);
                    DECLARE @after nvarchar(max) = (SELECT @replayed AS replayed, @ExpectedVersion AS expectedVersion FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
                    INSERT dbo.AuditRecords (Id, ActorType, ActorId, Action, TargetType, TargetId, OccurredAt, Reason, BeforeJson, AfterJson, CorrelationId)
                        VALUES (NEWID(), N'operator', USER_NAME(), N'provider.logs.replay_requested', N'provider_checkpoint',
                            LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', @issuerUtf8), 2)), SYSDATETIMEOFFSET(), @Reason, @before, @after, N'operator-provider-replay');
                    COMMIT TRANSACTION;
                    SELECT @replayed AS Replayed;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
        CreateProcedure(migration, """
            CREATE PROCEDURE dbo.usp_ReconcileProviderReceipts
                @Issuer nvarchar(max), @Events dbo.ProviderEventIds READONLY, @Reason nvarchar(max)
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                DECLARE @issuerUtf8 varbinary(max) = CONVERT(varbinary(max), CONVERT(varchar(max), @Issuer COLLATE Latin1_General_100_BIN2_UTF8));
                DECLARE @issuerKey varbinary(max) = @issuerUtf8 + 0x01;
                DECLARE @provided int = (SELECT COUNT(*) FROM @Events);
                IF @Issuer IS NULL OR LTRIM(RTRIM(@Issuer)) = N'' OR DATALENGTH(@issuerUtf8) > 512 OR @provided NOT BETWEEN 1 AND 100
                    OR @Reason IS NULL OR LTRIM(RTRIM(@Reason)) = N'' OR DATALENGTH(@Reason) > 2000
                    OR EXISTS (SELECT 1 FROM @Events WHERE LTRIM(RTRIM(EventId)) = N'' OR DATALENGTH(CONVERT(varchar(max), EventId COLLATE Latin1_General_100_BIN2_UTF8)) > 256)
                    OR EXISTS (SELECT 1 FROM @Events GROUP BY CONVERT(varbinary(257), CONVERT(varbinary(max), CONVERT(varchar(max), EventId COLLATE Latin1_General_100_BIN2_UTF8)) + 0x01) HAVING COUNT(*) > 1)
                    THROW 51022, 'Invalid provider receipt reconciliation request.', 1;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    DECLARE @matched int = (SELECT COUNT(*) FROM dbo.ProviderEventReceipts AS receipt
                        JOIN @Events AS supplied ON receipt.EventId = CONVERT(varbinary(max), CONVERT(varchar(max), supplied.EventId COLLATE Latin1_General_100_BIN2_UTF8)) + 0x01
                        WHERE receipt.Issuer = @issuerKey);
                    DECLARE @after nvarchar(max) = (SELECT @provided AS provided, @matched AS matched FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
                    INSERT dbo.AuditRecords (Id, ActorType, ActorId, Action, TargetType, TargetId, OccurredAt, Reason, AfterJson, CorrelationId)
                        VALUES (NEWID(), N'operator', USER_NAME(), N'provider.logs.reconciled', N'provider_checkpoint',
                            LOWER(CONVERT(varchar(64), HASHBYTES('SHA2_256', @issuerUtf8), 2)), SYSDATETIMEOFFSET(), @Reason, @after, N'operator-provider-reconcile');
                    COMMIT TRANSACTION;
                    SELECT @provided AS ProvidedCount, @matched AS MatchedCount;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """);
    }

    private static void CreateProcedure(MigrationBuilder migration, string sql) =>
        migration.Sql($"EXEC(N'{sql.Replace("'", "''", StringComparison.Ordinal)}');");
}
