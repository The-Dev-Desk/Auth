using System.Security.Cryptography;
using System.Text.Json;

namespace Identity.Infrastructure.Persistence.Idempotency;

/// <summary>Hashes provider principals into fixed-size idempotency identities.</summary>
internal static class IdempotencyHash
{
    /// <summary>Hashes the JSON-encoded issuer and subject pair using SHA-256.</summary>
    /// <param name="issuer">The authenticated provider issuer.</param>
    /// <param name="subject">The authenticated provider subject.</param>
    /// <returns>The thirty-two-byte principal hash.</returns>
    public static byte[] ForPrincipal(string issuer, string subject) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { issuer, subject }));
}
