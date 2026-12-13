using System.Security.Cryptography;

namespace Identity.Infrastructure.Security;

/// <summary>Encrypts and authenticates secret envelopes using AES-GCM.</summary>
internal static class AesGcmEnvelope
{
    /// <summary>Encrypts plaintext with a random twelve-byte nonce and a sixteen-byte authentication tag.</summary>
    /// <param name="key">The AES encryption key.</param>
    /// <param name="plaintext">The secret bytes to encrypt.</param>
    /// <param name="associatedData">The unencrypted context bound to the authentication tag.</param>
    /// <returns>The nonce, ciphertext, and authentication tag.</returns>
    public static (byte[] Nonce, byte[] Ciphertext, byte[] Tag) Encrypt(byte[] key, ReadOnlySpan<byte> plaintext, byte[] associatedData)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
        return (nonce, ciphertext, tag);
    }

    /// <summary>Authenticates and decrypts an envelope, clearing the plaintext buffer on authentication failure.</summary>
    /// <param name="key">The AES decryption key.</param>
    /// <param name="nonce">The encryption nonce.</param>
    /// <param name="ciphertext">The encrypted secret.</param>
    /// <param name="tag">The authentication tag.</param>
    /// <param name="associatedData">The context supplied during encryption.</param>
    /// <returns>The authenticated plaintext bytes.</returns>
    public static byte[] Decrypt(byte[] key, byte[] nonce, byte[] ciphertext, byte[] tag, byte[] associatedData)
    {
        var plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, tag.Length);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
            return plaintext;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
    }
}
