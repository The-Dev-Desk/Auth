using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Database.Migrations;

/// <summary>Installs fixed-window request budgets shared across API replicas.</summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261216180000_SharedRateLimits")]
public sealed class SharedRateLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE dbo.SharedRateLimitBuckets (
                Policy tinyint NOT NULL,
                WindowId bigint NOT NULL,
                Kind tinyint NOT NULL,
                BucketHash binary(32) NOT NULL,
                Hits int NOT NULL,
                KeyFingerprint binary(32) NULL,
                AnonymousLimit int NULL,
                AuthenticatedLimit int NULL,
                GlobalLimit int NULL,
                CONSTRAINT PK_SharedRateLimitBuckets PRIMARY KEY (Policy, WindowId, Kind, BucketHash)
            );
            """);
        var procedure = """
            CREATE PROCEDURE dbo.usp_ReserveSharedRateLimit
                @Policy tinyint, @KeyFingerprint binary(32), @SourceHash binary(32), @SubjectHash binary(32),
                @AnonymousLimit int, @AuthenticatedLimit int, @GlobalLimit int
            WITH EXECUTE AS OWNER
            AS
            BEGIN
                SET NOCOUNT ON;
                SET XACT_ABORT ON;
                IF @@TRANCOUNT <> 0 THROW 51200, 'Rate limiting requires an independent transaction.', 1;
                IF @Policy IS NULL OR @Policy NOT IN (1, 2) OR @KeyFingerprint IS NULL OR @SourceHash IS NULL
                    OR @AnonymousLimit IS NULL OR @AnonymousLimit NOT BETWEEN 1 AND 10000
                    OR @AuthenticatedLimit IS NULL OR @AuthenticatedLimit NOT BETWEEN 1 AND 10000
                    OR @GlobalLimit IS NULL OR @GlobalLimit NOT BETWEEN 1 AND 10000
                    THROW 51200, 'Invalid rate-limit parameters.', 1;
                BEGIN TRY
                    BEGIN TRANSACTION;
                    DECLARE @lockResult int, @resource nvarchar(255) = CONCAT(N'Identity.SharedRateLimit:', @Policy);
                    EXEC @lockResult = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                        @LockOwner = 'Transaction', @LockTimeout = 2000;
                    IF @lockResult < 0 THROW 51201, 'Rate-limit lock unavailable.', 1;

                    DECLARE @now datetime2 = SYSUTCDATETIME();
                    DECLARE @window bigint = DATEDIFF_BIG(minute, '20000101', @now);
                    DECLARE @globalHash binary(32) = CONVERT(binary(32), 0x00);
                    DECLARE @global int = COALESCE((SELECT Hits FROM dbo.SharedRateLimitBuckets
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 0 AND BucketHash = @globalHash), 0);
                    IF @global > 0 AND EXISTS (SELECT 1 FROM dbo.SharedRateLimitBuckets
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 0 AND BucketHash = @globalHash
                        AND (KeyFingerprint <> @KeyFingerprint OR AnonymousLimit <> @AnonymousLimit
                            OR AuthenticatedLimit <> @AuthenticatedLimit OR GlobalLimit <> @GlobalLimit
                            OR KeyFingerprint IS NULL OR AnonymousLimit IS NULL OR AuthenticatedLimit IS NULL OR GlobalLimit IS NULL))
                        THROW 51202, 'Inconsistent rate-limit configuration.', 1;
                    DECLARE @source int = COALESCE((SELECT Hits FROM dbo.SharedRateLimitBuckets
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 1 AND BucketHash = @SourceHash), 0);
                    DECLARE @subject int = COALESCE((SELECT Hits FROM dbo.SharedRateLimitBuckets
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 2 AND BucketHash = @SubjectHash), 0);
                    DECLARE @callerLimit int = CASE WHEN @SubjectHash IS NULL THEN @AnonymousLimit ELSE @AuthenticatedLimit END;
                    IF @global >= @GlobalLimit OR @source >= @callerLimit
                        OR (@SubjectHash IS NOT NULL AND @subject >= @callerLimit)
                    BEGIN
                        DECLARE @retry int = CAST(60 - DATEDIFF_BIG(second, '20000101', @now) % 60 AS int);
                        COMMIT TRANSACTION;
                        SELECT CAST(0 AS bit), @retry;
                        RETURN;
                    END

                    IF @global = 0
                        DELETE FROM dbo.SharedRateLimitBuckets WHERE Policy = @Policy AND WindowId < @window - 1;
                    UPDATE dbo.SharedRateLimitBuckets SET Hits = Hits + 1
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 0 AND BucketHash = @globalHash;
                    IF @@ROWCOUNT = 0 INSERT dbo.SharedRateLimitBuckets
                        (Policy, WindowId, Kind, BucketHash, Hits, KeyFingerprint, AnonymousLimit, AuthenticatedLimit, GlobalLimit)
                        VALUES (@Policy, @window, 0, @globalHash, 1, @KeyFingerprint, @AnonymousLimit, @AuthenticatedLimit, @GlobalLimit);
                    UPDATE dbo.SharedRateLimitBuckets SET Hits = Hits + 1
                        WHERE Policy = @Policy AND WindowId = @window AND Kind = 1 AND BucketHash = @SourceHash;
                    IF @@ROWCOUNT = 0 INSERT dbo.SharedRateLimitBuckets (Policy, WindowId, Kind, BucketHash, Hits)
                        VALUES (@Policy, @window, 1, @SourceHash, 1);
                    IF @SubjectHash IS NOT NULL
                    BEGIN
                        UPDATE dbo.SharedRateLimitBuckets SET Hits = Hits + 1
                            WHERE Policy = @Policy AND WindowId = @window AND Kind = 2 AND BucketHash = @SubjectHash;
                        IF @@ROWCOUNT = 0 INSERT dbo.SharedRateLimitBuckets (Policy, WindowId, Kind, BucketHash, Hits)
                            VALUES (@Policy, @window, 2, @SubjectHash, 1);
                    END
                    COMMIT TRANSACTION;
                    SELECT CAST(1 AS bit), 0;
                END TRY
                BEGIN CATCH
                    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
                    THROW;
                END CATCH
            END
            """;
        migrationBuilder.Sql($"EXEC(N'{procedure.Replace("'", "''", StringComparison.Ordinal)}');");
        migrationBuilder.Sql("""
            DENY SELECT, INSERT, UPDATE, DELETE, ALTER ON OBJECT::dbo.SharedRateLimitBuckets TO ApiRuntime;
            GRANT EXECUTE ON OBJECT::dbo.usp_ReserveSharedRateLimit TO ApiRuntime;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP PROCEDURE dbo.usp_ReserveSharedRateLimit;
        DROP TABLE dbo.SharedRateLimitBuckets;
        """);
}
