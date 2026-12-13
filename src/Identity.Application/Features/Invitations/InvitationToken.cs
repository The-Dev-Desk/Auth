using System.Security.Cryptography;

namespace Identity.Application.Features.Invitations;

/// <summary>Encodes and decodes canonical invitation tokens.</summary>
public static class InvitationToken
{
    /// <summary>Encodes an invitation identifier and secret as a token.</summary>
    /// <param name="invitationId">The invitation identifier.</param>
    /// <param name="token">The 32-byte invitation secret.</param>
    /// <returns>The canonical invitation token.</returns>
    /// <exception cref="ArgumentException">The identifier or secret is invalid.</exception>
    public static string Encode(Guid invitationId, ReadOnlySpan<byte> token)
    {
        if (invitationId == Guid.Empty || token.Length != 32)
        {
            throw new ArgumentException("The invitation token is invalid.");
        }

        return $"{invitationId:N}.{Convert.ToBase64String(token).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";
    }

    /// <summary>Decodes a canonical invitation token.</summary>
    /// <param name="value">The token to decode.</param>
    /// <param name="invitationId">The decoded invitation identifier, if valid.</param>
    /// <param name="token">The decoded secret bytes, if valid.</param>
    /// <returns><see langword="true"/> if the token is valid.</returns>
    public static bool TryDecode(string? value, out Guid invitationId, out byte[]? token)
    {
        invitationId = Guid.Empty;
        token = null;

        if (value is not { Length: 76 } || value[32] != '.' || !Guid.TryParseExact(value.AsSpan(0, 32), "N", out var parsedId) ||
            parsedId == Guid.Empty || !value.AsSpan(33).ToArray().All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return false;
        }

        var buffer = new byte[32];
        var encoded = value[33..].Replace('-', '+').Replace('_', '/') + "=";

        if (!Convert.TryFromBase64String(encoded, buffer, out var written) || written != 32 || Encode(parsedId, buffer) != value)
        {
            CryptographicOperations.ZeroMemory(buffer);
            return false;
        }

        invitationId = parsedId;
        token = buffer;

        return true;
    }
}
