using Identity.Application.Operations;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Reads invitation queue backlog, failures, and oldest due-work age from SQL Server.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class OperationalMonitorStore(IdentityDbContext db) : IOperationalMonitor
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<QueueHealth>> ReadAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            if (db.Database.GetDbConnection() is not SqlConnection connection)
                throw new InvalidOperationException("Operational monitoring requires SQL Server.");

            await using var command = new SqlCommand("""
                WITH work AS (
                    SELECT secret.DeliveryStatus AS status,
                        CASE WHEN organization.Status = N'active' AND invitation.Status = N'pending'
                                  AND invitation.ExpiresAt > SYSUTCDATETIME() AND secret.ExpiresAt > SYSUTCDATETIME()
                            THEN CASE WHEN secret.DeliveryStatus = N'pending' THEN secret.DeliveryAvailableAt
                                      WHEN secret.DeliveryStatus = N'processing' THEN secret.DeliveryLeaseUntil END END AS due_at
                    FROM dbo.OutboxSecrets AS secret
                    JOIN dbo.Organizations AS organization ON organization.Id = secret.OrganizationId
                    JOIN dbo.Invitations AS invitation ON invitation.Id = secret.InvitationId AND invitation.OrganizationId = secret.OrganizationId
                )
                SELECT COUNT_BIG(CASE WHEN due_at <= SYSUTCDATETIME() THEN 1 END),
                    COUNT_BIG(CASE WHEN status = N'failed' THEN 1 END),
                    COALESCE(CONVERT(float, DATEDIFF_BIG(microsecond, MIN(CASE WHEN due_at <= SYSUTCDATETIME() THEN due_at END), SYSUTCDATETIME())) / 1000000.0, 0)
                FROM work;
                """, connection, (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("The queue monitor returned no result.");

            return [new QueueHealth("invitation", reader.GetInt64(0), reader.GetInt64(1), reader.GetDouble(2))];
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
