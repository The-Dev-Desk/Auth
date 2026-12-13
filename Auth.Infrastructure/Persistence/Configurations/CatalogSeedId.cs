using System.Security.Cryptography;
using System.Text;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>Derives stable identifiers for seeded role and permission catalog entries.</summary>
internal static class CatalogSeedId
{
    /// <summary>Creates a GUID from the first sixteen bytes of the versioned catalog key's SHA-256 hash.</summary>
    /// <param name="kind">The catalog entry kind.</param>
    /// <param name="code">The catalog entry code.</param>
    /// <returns>The deterministic catalog identifier.</returns>
    public static Guid Create(string kind, string code)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"auth:v1:{kind}:{code}"));
        return new Guid(bytes.AsSpan(0, 16));
    }
}
