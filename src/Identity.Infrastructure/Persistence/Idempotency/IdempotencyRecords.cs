using System.Security.Cryptography;
using System.Text.Json;
using Identity.Infrastructure.Persistence.Database;
using Identity.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Persistence.Idempotency;

/// <summary>Finds, compares, and creates persisted idempotent request and response records.</summary>
internal static class IdempotencyRecords
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Finds a response record by principal, operation, and idempotency key.</summary>
    /// <param name="db">The authentication database context.</param>
    /// <param name="principalHash">The hashed authenticated principal.</param>
    /// <param name="operation">The operation code.</param>
    /// <param name="key">The client idempotency key.</param>
    /// <param name="cancellationToken">The token used to cancel the query.</param>
    /// <returns>The matching record, or null.</returns>
    public static Task<IdempotencyRecord?> FindAsync(IdentityDbContext db, byte[] principalHash, string operation,
        string key, CancellationToken cancellationToken) =>
        db.Set<IdempotencyRecord>().AsNoTracking().SingleOrDefaultAsync(
            record => record.PrincipalHash == principalHash && record.Operation == operation && record.Key == key, cancellationToken);

    /// <summary>Compares request hashes in fixed time.</summary>
    /// <param name="record">The stored response record.</param>
    /// <param name="requestHash">The incoming request hash.</param>
    /// <returns>Whether the incoming request matches the stored request.</returns>
    public static bool MatchesRequest(IdempotencyRecord record, byte[] requestHash) =>
        CryptographicOperations.FixedTimeEquals(record.RequestHash, requestHash);

    /// <summary>Hashes a request's web-format JSON using SHA-256.</summary>
    /// <typeparam name="T">The request type.</typeparam>
    /// <param name="request">The request to hash.</param>
    /// <returns>The thirty-two-byte request hash.</returns>
    public static byte[] HashJsonRequest<T>(T request) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions));

    /// <summary>Deserializes a stored response, rejecting a null result.</summary>
    /// <typeparam name="T">The response reference type.</typeparam>
    /// <param name="record">The stored response record.</param>
    /// <param name="invalidResponseMessage">The error message used when deserialization yields null.</param>
    /// <returns>The deserialized response.</returns>
    public static T ReadResponse<T>(IdempotencyRecord record, string invalidResponseMessage) where T : class =>
        JsonSerializer.Deserialize<T>(record.ResponseJson, JsonOptions)
            ?? throw new InvalidOperationException(invalidResponseMessage);

    /// <summary>Creates a serialized response record expiring twenty-four hours after the supplied time.</summary>
    /// <typeparam name="T">The response type.</typeparam>
    /// <param name="principalHash">The hashed authenticated principal.</param>
    /// <param name="operation">The operation code.</param>
    /// <param name="key">The client idempotency key.</param>
    /// <param name="requestHash">The hashed request.</param>
    /// <param name="response">The response to serialize.</param>
    /// <param name="now">The record creation time.</param>
    /// <returns>The new idempotency record.</returns>
    public static IdempotencyRecord Create<T>(byte[] principalHash, string operation, string key, byte[] requestHash,
        T response, DateTimeOffset now) => new()
        {
            Id = Guid.NewGuid(),
            PrincipalHash = principalHash,
            Operation = operation,
            Key = key,
            RequestHash = requestHash,
            ResponseJson = JsonSerializer.Serialize(response, JsonOptions),
            ExpiresAt = now.AddHours(24)
        };
}
