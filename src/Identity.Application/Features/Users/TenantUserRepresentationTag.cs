using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Identity.Application.Features.Users;

/// <summary>Creates a validator for the complete tenant-user representation and its membership version.</summary>
public static class TenantUserRepresentationTag
{
    /// <summary>Creates an opaque validator for the supplied representation.</summary>
    /// <param name="user">The tenant-user representation.</param>
    /// <returns>The unquoted validator value.</returns>
    public static string Create(TenantUserDetails user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(user));
        return $"{user.Version.ToString(CultureInfo.InvariantCulture)}-{Convert.ToHexString(hash)}";
    }

}
