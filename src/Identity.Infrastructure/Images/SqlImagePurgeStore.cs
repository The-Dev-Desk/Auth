using System.Data;
using System.Transactions;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Images;

/// <summary>Accesses image purge reservations using independent SQL operations.</summary>
/// <param name="db">The independent database context.</param>
/// <param name="kind">The image owner namespace.</param>
internal sealed class SqlImagePurgeStore(IdentityDbContext db, ImageOwnerKind kind) : IImagePurgeStore
{
    /// <inheritdoc />
    public ImageOwnerKind Kind => kind;

    /// <summary>Reserves an eligible organization purge before removing its image.</summary>
    /// <param name="organizationId">The archived organization.</param>
    /// <param name="expectedVersion">The version observed by the purge caller.</param>
    /// <param name="operationId">The durable deletion operation.</param>
    /// <param name="now">The eligibility clock.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when reserved or already reserved by this operation; false when ineligible.</returns>
    internal async Task<bool> ReserveOrganizationAsync(Guid organizationId, long expectedVersion, Guid operationId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (kind != ImageOwnerKind.Organization)
            throw new InvalidOperationException("Only organization image purges can be reserved by this operation.");
        return (int)(await ExecuteAsync("dbo.usp_ReserveOrganizationImagePurge", organizationId, operationId,
            expectedVersion, now, cancellationToken))! switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidOperationException("The image purge procedure returned an unexpected result.")
        };
    }

    /// <inheritdoc />
    public async Task<bool> IsReservedAsync(Guid ownerId, Guid operationId, CancellationToken cancellationToken) =>
        (bool)(await ExecuteAsync(Procedure("Check"), ownerId, operationId,
            null, null, cancellationToken))!;

    /// <inheritdoc />
    public async Task CompleteAsync(Guid ownerId, Guid operationId, CancellationToken cancellationToken) =>
        _ = await ExecuteAsync(Procedure("Complete"), ownerId, operationId,
            null, null, cancellationToken);

    /// <summary>Checks whether a pending account deletion still has an image slot.</summary>
    /// <param name="userId">The disabled account.</param>
    /// <param name="operationId">The durable deletion request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>True when cleanup must be configured before provider deletion.</returns>
    internal async Task<bool> HasUserSlotAsync(Guid userId, Guid operationId, CancellationToken cancellationToken)
    {
        if (kind != ImageOwnerKind.User)
            throw new InvalidOperationException("Only account deletion can check a user image slot.");
        return (bool)(await ExecuteAsync(Procedure("HasSlot"), userId, operationId, null, null, cancellationToken))!;
    }

    private string Procedure(string action) => kind switch
    {
        ImageOwnerKind.User => $"dbo.usp_{action}UserImagePurge",
        ImageOwnerKind.Organization => $"dbo.usp_{action}OrganizationImagePurge",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private async Task<object?> ExecuteAsync(string procedure, Guid ownerId, Guid operationId,
        long? expectedVersion, DateTimeOffset? now, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null || Transaction.Current is not null)
            throw new InvalidOperationException("Image purge requires an independent database connection.");
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand(procedure, (SqlConnection)db.Database.GetDbConnection())
            { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add(kind == ImageOwnerKind.Organization ? "@OrganizationId" : "@UserId",
                SqlDbType.UniqueIdentifier).Value = ownerId;
            command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = operationId;
            if (expectedVersion.HasValue)
                command.Parameters.Add("@ExpectedVersion", SqlDbType.BigInt).Value = expectedVersion.Value;
            if (now.HasValue)
                command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = now.Value;
            return await command.ExecuteScalarAsync(cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
