using System.Data;
using System.Transactions;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Images;

/// <summary>Describes access to an image slot.</summary>
internal enum ImageAccessStatus
{
    /// <summary>The owner is inaccessible to the caller.</summary>
    Inaccessible,
    /// <summary>The accessible owner has no image.</summary>
    Absent,
    /// <summary>The image has a pending mutation and is not readable yet.</summary>
    Pending,
    /// <summary>The image may be read from its fenced slot.</summary>
    Available
}

/// <summary>Reports image access and its authorized owner.</summary>
/// <param name="Status">The image access state.</param>
/// <param name="OwnerId">The authorized owner identifier, if accessible.</param>
internal sealed record ImageAccessResult(ImageAccessStatus Status, Guid? OwnerId = null);

/// <summary>Checks current user and membership access to image slots.</summary>
/// <param name="db">The independent database context.</param>
internal sealed class SqlImageAccessStore(IdentityDbContext db) : IImageAccessStore
{
    /// <summary>Checks current authorization and image state without reading the image bytes.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="kind">The image owner namespace.</param>
    /// <param name="organizationId">The organization for logo reads, otherwise null.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current access state and owner identifier.</returns>
    public async Task<ImageAccessResult> CheckAsync(string issuer, string subject, ImageOwnerKind kind,
        Guid? organizationId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null || Transaction.Current is not null)
            throw new InvalidOperationException("Image access requires an independent database connection.");
        ImageSqlIdentity.Validate(issuer, subject);
        if (kind is not (ImageOwnerKind.User or ImageOwnerKind.Organization) ||
            (kind == ImageOwnerKind.User && organizationId.HasValue) ||
            (kind == ImageOwnerKind.Organization && (organizationId is null || organizationId == Guid.Empty)))
            throw new ArgumentException("Invalid image access parameters.");
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand("dbo.usp_CheckImageAccess",
                (SqlConnection)db.Database.GetDbConnection()) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@Issuer", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(issuer);
            command.Parameters.Add("@Subject", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(subject);
            command.Parameters.Add("@Kind", SqlDbType.TinyInt).Value = (byte)kind;
            command.Parameters.Add("@OrganizationId", SqlDbType.UniqueIdentifier).Value = organizationId is null
                ? DBNull.Value : organizationId.Value;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Image access returned no result.");
            var status = reader.GetInt32(0);
            return status switch
            {
                0 when reader.IsDBNull(1) => new(ImageAccessStatus.Inaccessible),
                1 when !reader.IsDBNull(1) => new(ImageAccessStatus.Absent, reader.GetGuid(1)),
                2 when !reader.IsDBNull(1) => new(ImageAccessStatus.Pending, reader.GetGuid(1)),
                3 when !reader.IsDBNull(1) => new(ImageAccessStatus.Available, reader.GetGuid(1)),
                _ => throw new InvalidOperationException("Image access returned an unexpected result.")
            };
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
