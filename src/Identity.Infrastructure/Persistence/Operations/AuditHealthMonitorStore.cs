using Identity.Application.Operations;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Database.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Reads audit trigger integrity and retention health through the database health procedure.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class AuditHealthMonitorStore(IdentityDbContext db) : IAuditHealthMonitor
{
    /// <inheritdoc />
    public async Task<AuditHealth> ReadAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            if (db.Database.GetDbConnection() is not SqlConnection connection)
                throw new InvalidOperationException("Audit health monitoring requires SQL Server.");

            await using var command = new SqlCommand("EXEC dbo.usp_GetAuditHealth @definition;",
                connection, (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
            command.Parameters.AddWithValue("@definition", DatabaseOperationsSql.AuditTriggerDefinition);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("The audit health monitor returned no result.");

            return new AuditHealth(reader.GetBoolean(0), reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetInt64(2));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
