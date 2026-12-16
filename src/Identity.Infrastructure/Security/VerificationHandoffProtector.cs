using System.Security.Cryptography;
using System.Text.Json;
using Identity.Application.Features.Users.Verification;

namespace Identity.Infrastructure.Security;

/// <summary>Protects verification handoffs with versioned AES-GCM keys.</summary>
/// <param name="keys">The provider of owned encryption keys.</param>
public sealed class VerificationHandoffProtector(IInvitationEncryptionKeyProvider keys) : IVerificationHandoffProtector
{
    private static readonly byte[] AssociatedData = "identity-verification-handoff-v1"u8.ToArray();

    /// <inheritdoc />
    public async Task<string> ProtectAsync(VerificationHandoff handoff, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        var key = await keys.GetOwnedActiveKeyAsync(cancellationToken);
        byte[]? plaintext = null;
        try
        {
            plaintext = JsonSerializer.SerializeToUtf8Bytes(handoff);
            if (!ValidVersion(key.Version) || key.Value.Length != 32 || plaintext.Length > 4096)
                throw new InvalidOperationException("The verification handoff or encryption key is invalid.");

            var (nonce, ciphertext, tag) = AesGcmEnvelope.Encrypt(key.Value, plaintext, AssociatedData);
            var envelope = new byte[nonce.Length + tag.Length + ciphertext.Length];
            nonce.CopyTo(envelope, 0);
            tag.CopyTo(envelope, nonce.Length);
            ciphertext.CopyTo(envelope, nonce.Length + tag.Length);
            return $"v1.{key.Version}.{Encode(envelope)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key.Value);
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public async Task<VerificationHandoff?> UnprotectAsync(string? credential, CancellationToken cancellationToken)
    {
        if (credential is not { Length: > 37 and <= 6000 })
            return null;
        var parts = credential.Split('.');
        if (parts.Length != 3 || parts[0] != "v1" || !ValidVersion(parts[1]) ||
            parts[2].Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
            return null;

        byte[] envelope;
        try
        {
            var encoded = parts[2].Replace('-', '+').Replace('_', '/');
            envelope = Convert.FromBase64String(encoded.PadRight(encoded.Length + (4 - encoded.Length % 4) % 4, '='));
            if (envelope.Length is < 29 or > 4124 || !string.Equals(Encode(envelope), parts[2], StringComparison.Ordinal))
                return null;
        }
        catch (FormatException)
        {
            return null;
        }

        var key = await keys.GetOwnedKeyAsync(parts[1], cancellationToken);
        byte[]? plaintext = null;
        try
        {
            if (key.Length != 32)
                throw new InvalidOperationException("The verification encryption key is invalid.");
            plaintext = AesGcmEnvelope.Decrypt(key, envelope[..12], envelope[28..], envelope[12..28], AssociatedData);
            return JsonSerializer.Deserialize<VerificationHandoff>(plaintext);
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (plaintext is not null)
                CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static bool ValidVersion(string? version) =>
        version is { Length: 32 } && version.All(char.IsAsciiHexDigit);

    private static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
