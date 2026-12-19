using System.Data;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Identity.Infrastructure.Persistence.Organizations.Deletion;

/// <summary>Deletes an eligible archived organization while retaining its audit history.</summary>
/// <param name="db">The database context using the deletion role for mutations or a deletion/recovery role for reads.</param>
/// <param name="timeProvider">The clock used for the eligibility cutoff.</param>
internal sealed class OrganizationDeletionStore(IdentityDbContext db, TimeProvider timeProvider)
{
    /// <summary>Deletes an archived organization only if its version and retention period still match.</summary>
    /// <param name="organizationId">The organization to delete.</param>
    /// <param name="expectedVersion">The version observed by the caller.</param>
    /// <param name="operationId">The durable journal operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when deleted or already applied with this operation ID; false when unavailable, changed, or not yet eligible.</returns>
    public async Task<bool> DeleteAsync(Guid organizationId, long expectedVersion, Guid operationId, CancellationToken cancellationToken) =>
        await ExecuteAsync(organizationId, expectedVersion, operationId, false, cancellationToken) switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidOperationException("Unexpected deletion result.")
        };

    /// <summary>Verifies the marker and absence of the organization and dependent rows.</summary>
    /// <param name="organizationId">The original organization identifier.</param>
    /// <param name="operationId">The durable journal operation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The database's verified operation state.</returns>
    public async Task<OrganizationDeletionVerification> VerifyAsync(Guid organizationId, Guid operationId, CancellationToken cancellationToken) =>
        (OrganizationDeletionVerification)await ExecuteAsync(organizationId, 0, operationId, true, cancellationToken);

    /// <summary>Reads the database's committed deletion markers for journal completeness checks.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recorded operation and organization identifiers.</returns>
    public async Task<IReadOnlyList<(Guid OperationId, Guid OrganizationId)>> ListMarkersAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var placeholder = new Guid("00000000-0000-0000-0000-000000000001");
            await using var command = CreateCommand(placeholder, 0, placeholder, 2);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var markers = new List<(Guid, Guid)>();
            while (await reader.ReadAsync(cancellationToken))
                markers.Add((reader.GetGuid(0), reader.GetGuid(1)));
            return markers;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>Reads image purge reservations for journal completeness checks.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The reserved operation, organization, and current version.</returns>
    public async Task<IReadOnlyList<(Guid OperationId, Guid OrganizationId, long Version)>> ListImagePurgeIntentsAsync(CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand("dbo.usp_ListOrganizationImagePurgeIntents",
                (SqlConnection)db.Database.GetDbConnection()) { CommandType = CommandType.StoredProcedure };
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var intents = new List<(Guid, Guid, long)>();
            while (await reader.ReadAsync(cancellationToken))
                intents.Add((reader.GetGuid(0), reader.GetGuid(1), reader.GetInt64(2)));
            return intents;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<int> ExecuteAsync(Guid organizationId, long expectedVersion, Guid operationId, bool verify, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = CreateCommand(organizationId, expectedVersion, operationId, verify ? (byte)1 : (byte)0);
            var result = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
            return result is >= 0 and <= 2 ? result : throw new InvalidOperationException("Unexpected deletion verification result.");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private SqlCommand CreateCommand(Guid organizationId, long expectedVersion, Guid operationId, byte mode)
    {
        var connection = (SqlConnection)db.Database.GetDbConnection();
        var procedure = mode switch
        {
            0 => "dbo.usp_DeleteArchivedOrganization",
            1 => "dbo.usp_VerifyOrganizationDeletion",
            2 => "dbo.usp_ListOrganizationDeletionMarkers",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var command = new SqlCommand(procedure, connection,
            (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction())
        { CommandType = CommandType.StoredProcedure };
        if (mode != 2)
        {
            command.Parameters.Add("@OrganizationId", SqlDbType.UniqueIdentifier).Value = organizationId;
            command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = operationId;
        }
        if (mode == 0)
        {
            command.Parameters.Add("@ExpectedVersion", SqlDbType.BigInt).Value = expectedVersion;
            command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = timeProvider.GetUtcNow();
        }
        return command;
    }
}

/// <summary>Verification of a deletion marker and its target.</summary>
internal enum OrganizationDeletionVerification
{
    /// <summary>No marker is recorded.</summary>
    NotRecorded = 0,
    /// <summary>The matching marker exists and its target is absent.</summary>
    Applied = 1,
    /// <summary>The marker or target conflicts with the journal.</summary>
    Conflict = 2
}
