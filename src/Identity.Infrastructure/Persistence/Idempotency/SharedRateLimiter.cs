using System.Data;
using System.Data.Common;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Idempotency;

/// <summary>Reserves shared request limits using the identity database.</summary>
/// <param name="db">The identity database context.</param>
internal sealed class SharedRateLimiter(IdentityDbContext db) : ISharedRateLimiter
{
    /// <inheritdoc />
    public async Task<SharedRateLimitResult> TryAcquireAsync(byte policy, byte[] keyFingerprint, byte[] sourceHash,
        byte[]? subjectHash, int anonymousLimit, int authenticatedLimit, int globalLimit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keyFingerprint);
        ArgumentNullException.ThrowIfNull(sourceHash);
        if (keyFingerprint.Length != 32 || sourceHash.Length != 32 || (subjectHash is not null && subjectHash.Length != 32))
            throw new ArgumentException("Rate-limit hashes must contain exactly 32 bytes.");

        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "dbo.usp_ReserveSharedRateLimit";
            command.CommandType = CommandType.StoredProcedure;
            command.CommandTimeout = 5;
            Add(command, "@Policy", DbType.Byte, policy);
            Add(command, "@KeyFingerprint", DbType.Binary, keyFingerprint, 32);
            Add(command, "@SourceHash", DbType.Binary, sourceHash, 32);
            Add(command, "@SubjectHash", DbType.Binary, subjectHash ?? (object)DBNull.Value, 32);
            Add(command, "@AnonymousLimit", DbType.Int32, anonymousLimit);
            Add(command, "@AuthenticatedLimit", DbType.Int32, authenticatedLimit);
            Add(command, "@GlobalLimit", DbType.Int32, globalLimit);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("The shared rate limiter returned no result.");

            var result = new SharedRateLimitResult(reader.GetBoolean(0), reader.GetInt32(1));
            if ((result.Allowed && result.RetryAfterSeconds != 0) ||
                (!result.Allowed && result.RetryAfterSeconds is < 1 or > 60) ||
                await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("The shared rate limiter returned an invalid result.");
            return result;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static void Add(DbCommand command, string name, DbType type, object value, int size = 0)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        if (size != 0) parameter.Size = size;
        command.Parameters.Add(parameter);
    }
}
