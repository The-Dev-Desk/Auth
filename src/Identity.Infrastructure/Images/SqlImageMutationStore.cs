using System.Data;
using System.Text;
using System.Transactions;
using Identity.Application.Validation;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Identifiers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Images;

/// <summary>Describes the result of staging an authorized image mutation.</summary>
internal enum ImageStageStatus
{
    /// <summary>The owner is inaccessible.</summary>
    Inaccessible,
    /// <summary>The actor lacks permission to change the image.</summary>
    Forbidden,
    /// <summary>The expected organization version is stale.</summary>
    PreconditionFailed,
    /// <summary>Another operation is already pending for the slot.</summary>
    Busy,
    /// <summary>The mutation has been durably staged.</summary>
    Staged
}

/// <summary>Reports the outcome and target of a staged image mutation.</summary>
/// <param name="Status">The staging outcome.</param>
/// <param name="OwnerId">The user or organization identifier, when staged.</param>
/// <param name="Version">The new organization version, when applicable.</param>
internal sealed record ImageStageResult(ImageStageStatus Status, Guid? OwnerId = null, long? Version = null);

/// <summary>Stages authorized image mutations in independent SQL transactions.</summary>
/// <param name="db">The independent database context.</param>
internal sealed class SqlImageMutationStore(IdentityDbContext db)
{
    /// <summary>Stages a profile image for the authenticated active user.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="operationId">The unique operation identifier.</param>
    /// <param name="content">The normalized PNG bytes, or empty bytes for removal.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The staging outcome and user identifier.</returns>
    internal Task<ImageStageResult> StageUserAsync(string issuer, string subject, Guid operationId, byte[] content,
        string correlationId, CancellationToken cancellationToken) =>
        StageAsync(issuer, subject, null, null, operationId, content, correlationId, cancellationToken);

    /// <summary>Stages a logo for an authorized organization member.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    /// <param name="organizationId">The organization whose logo is changing.</param>
    /// <param name="expectedVersion">The expected organization version.</param>
    /// <param name="operationId">The unique operation identifier.</param>
    /// <param name="content">The normalized PNG bytes, or empty bytes for removal.</param>
    /// <param name="correlationId">The audit correlation identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The staging outcome and updated organization version.</returns>
    internal Task<ImageStageResult> StageOrganizationAsync(string issuer, string subject, Guid organizationId,
        long expectedVersion, Guid operationId, byte[] content, string correlationId, CancellationToken cancellationToken) =>
        StageAsync(issuer, subject, organizationId, expectedVersion, operationId, content, correlationId, cancellationToken);

    private async Task<ImageStageResult> StageAsync(string issuer, string subject, Guid? organizationId, long? expectedVersion,
        Guid operationId, byte[] content, string correlationId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null || Transaction.Current is not null)
            throw new InvalidOperationException("Image staging requires an independent database connection.");
        ImageSqlIdentity.Validate(issuer, subject);
        ArgumentNullException.ThrowIfNull(content);
        if (operationId == Guid.Empty || organizationId == Guid.Empty ||
            organizationId.HasValue != expectedVersion.HasValue || expectedVersion < 0 ||
            content.Length > ImageNormalizer.MaximumInputBytes || !RequestIdentifierValidation.IsValidCorrelationId(correlationId))
            throw new ArgumentException("Invalid image staging parameters.");
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new SqlCommand(organizationId.HasValue ? "dbo.usp_StageOrganizationImage" : "dbo.usp_StageUserImage",
                (SqlConnection)db.Database.GetDbConnection()) { CommandType = CommandType.StoredProcedure };
            command.Parameters.Add("@Issuer", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(issuer);
            command.Parameters.Add("@Subject", SqlDbType.VarBinary, 513).Value = OrdinalString.Encode(subject);
            command.Parameters.Add("@OperationId", SqlDbType.UniqueIdentifier).Value = operationId;
            command.Parameters.Add("@Content", SqlDbType.VarBinary, -1).Value = content;
            command.Parameters.Add("@CorrelationId", SqlDbType.NVarChar, 64).Value = correlationId;
            if (organizationId.HasValue)
            {
                command.Parameters.Add("@OrganizationId", SqlDbType.UniqueIdentifier).Value = organizationId.Value;
                command.Parameters.Add("@ExpectedVersion", SqlDbType.BigInt).Value = expectedVersion!.Value;
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Image staging returned no result.");
            var result = reader.GetInt32(0);
            if (!organizationId.HasValue)
                return result switch
                {
                    0 => new(ImageStageStatus.Inaccessible),
                    1 => new(ImageStageStatus.Busy),
                    2 when !reader.IsDBNull(1) => new(ImageStageStatus.Staged, reader.GetGuid(1)),
                    _ => throw new InvalidOperationException("Image staging returned an unexpected result.")
                };
            return result switch
            {
                0 => new(ImageStageStatus.Inaccessible),
                1 => new(ImageStageStatus.Forbidden),
                2 => new(ImageStageStatus.PreconditionFailed),
                3 => new(ImageStageStatus.Busy),
                4 when !reader.IsDBNull(1) => new(ImageStageStatus.Staged, organizationId, reader.GetInt64(1)),
                _ => throw new InvalidOperationException("Image staging returned an unexpected result.")
            };
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}

/// <summary>Validates identity strings before encoding them into bounded SQL parameters.</summary>
internal static class ImageSqlIdentity
{
    /// <summary>Rejects empty or oversized identity strings.</summary>
    /// <param name="issuer">The authenticated issuer.</param>
    /// <param name="subject">The authenticated subject.</param>
    internal static void Validate(string issuer, string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        if (Encoding.UTF8.GetByteCount(issuer) > 512 || Encoding.UTF8.GetByteCount(subject) > 512)
            throw new ArgumentException("Identity identifiers are too long.");
    }
}
