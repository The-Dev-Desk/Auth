using Identity.Application.ProviderLogs;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Operations;

/// <summary>Reads provider-ingestion checkpoint health through the restricted database procedure.</summary>
/// <param name="db">The authentication database context.</param>
internal sealed class ProviderCheckpointMonitorStore(IdentityDbContext db) : IProviderCheckpointMonitor
{
    /// <inheritdoc />
    public async Task<ProviderCheckpointHealth> ReadAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            if (db.Database.GetDbConnection() is not SqlConnection connection)
                throw new InvalidOperationException("Provider checkpoint monitoring requires SQL Server.");

            await using var command = new SqlCommand("EXEC dbo.usp_GetProviderCheckpointHealth;",
                connection, (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("The provider checkpoint monitor returned no result.");

            return new ProviderCheckpointHealth(reader.GetInt64(0), reader.GetInt64(1), reader.GetDouble(2));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
