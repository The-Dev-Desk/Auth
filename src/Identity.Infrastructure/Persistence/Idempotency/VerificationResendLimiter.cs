using Identity.Application.Identity;
using System.Security.Cryptography;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Idempotency;

internal sealed class VerificationResendLimiter(IdentityDbContext db) : IVerificationResendLimiter
{
    private static readonly byte[] GlobalPrincipal = SHA256.HashData("identity-verification-email-global-v1"u8);
    private static readonly byte[] GlobalOperation = OrdinalString.Encode("verification-email-global");

    public async Task<bool> TryAcquireAsync(string issuer, string subject, CancellationToken cancellationToken)
    {
        var principal = IdempotencyHash.ForPrincipal(issuer, subject);
        var operation = OrdinalString.Encode("verification-email-resend");
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO dbo.IdempotencyRecords (Id, PrincipalHash, Operation, [Key], RequestHash, ResponseJson, ExpiresAt)
                SELECT NEWID(), {principal}, {operation},
                    CONVERT(varbinary(128), CONVERT(varchar(32), DATEDIFF_BIG(minute, '20000101', SYSUTCDATETIME()) / 10)) + 0x01,
                    {principal}, N'[]', DATEADD(minute, 20, SYSUTCDATETIME())
                """, cancellationToken);
        }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            return false;
        }

        try
        {
            // Unique slots serialize competing replicas without requiring UPDATE privileges.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @now datetime2 = SYSUTCDATETIME();
                DECLARE @window bigint = DATEDIFF_BIG(minute, '20000101', @now) / 10;
                DECLARE @slot int;
                WHILE 1 = 1
                BEGIN
                    SET @slot = NULL;
                    WITH slots AS
                    (
                        SELECT 0 AS n
                        UNION ALL
                        SELECT n + 1 FROM slots WHERE n < 99
                    )
                    SELECT TOP (1) @slot = n FROM slots
                    WHERE NOT EXISTS
                    (
                        SELECT 1 FROM dbo.IdempotencyRecords
                        WHERE PrincipalHash = {GlobalPrincipal} AND Operation = {GlobalOperation}
                          AND [Key] = CONVERT(varbinary(128), CONVERT(varchar(32), @window) + ':' + CONVERT(varchar(3), n)) + 0x01
                    )
                    ORDER BY n OPTION (MAXRECURSION 100);

                    IF @slot IS NULL THROW 51001, 'Verification request budget exhausted.', 1;
                    BEGIN TRY
                        INSERT INTO dbo.IdempotencyRecords (Id, PrincipalHash, Operation, [Key], RequestHash, ResponseJson, ExpiresAt)
                        VALUES (NEWID(), {GlobalPrincipal}, {GlobalOperation},
                            CONVERT(varbinary(128), CONVERT(varchar(32), @window) + ':' + CONVERT(varchar(3), @slot)) + 0x01,
                            {GlobalPrincipal}, N'[]', DATEADD(minute, 20, @now));
                        BREAK;
                    END TRY
                    BEGIN CATCH
                        IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
                    END CATCH
                END
                """, cancellationToken);
            return true;
        }
        catch (SqlException error) when (error.Number == 51001)
        {
            return false;
        }
    }
}
