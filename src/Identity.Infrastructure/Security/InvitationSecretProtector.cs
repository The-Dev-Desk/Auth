using System.Security.Cryptography;
using Identity.Application.Features.Invitations.Secrets;

namespace Identity.Infrastructure.Security;

/// <summary>Protects invitation tokens with versioned AES-GCM keys.</summary>
/// <param name="keys">The provider of owned invitation encryption keys.</param>
public sealed class InvitationSecretProtector(IInvitationEncryptionKeyProvider keys) : IInvitationSecretProtector
{
    /// <inheritdoc />
    public async Task<ProtectedInvitationSecret> ProtectAsync(Guid organizationId, Guid invitationId, Guid messageId,
        ReadOnlyMemory<byte> token, CancellationToken cancellationToken)
    {
        var associatedData = AssociatedData(organizationId, invitationId, messageId);
        if (token.Length != 32)
            throw new ArgumentException("Invitation tokens must contain 32 bytes.", nameof(token));

        var key = await keys.GetOwnedActiveKeyAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(key.Value);

        try
        {
            if (string.IsNullOrWhiteSpace(key.Version) || key.Version.Length > 64 || key.Value.Length != 32)
                throw new InvalidOperationException("The active invitation encryption key is invalid.");

            var (nonce, ciphertext, tag) = AesGcmEnvelope.Encrypt(key.Value, token.Span, associatedData);
            return new ProtectedInvitationSecret(key.Version, nonce, ciphertext, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key.Value);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> UnprotectAsync(Guid organizationId, Guid invitationId, Guid messageId,
        ProtectedInvitationSecret secret, CancellationToken cancellationToken)
    {
        var associatedData = AssociatedData(organizationId, invitationId, messageId);
        ArgumentNullException.ThrowIfNull(secret);

        if (string.IsNullOrWhiteSpace(secret.KeyVersion) || secret.KeyVersion.Length > 64 ||
            secret.Nonce is not { Length: 12 } || secret.Ciphertext is not { Length: 32 } || secret.Tag is not { Length: 16 })
            throw new ArgumentException("The protected invitation secret is invalid.", nameof(secret));

        var key = await keys.GetOwnedKeyAsync(secret.KeyVersion, cancellationToken);
        ArgumentNullException.ThrowIfNull(key);

        try
        {
            if (key.Length != 32)
                throw new InvalidOperationException("The invitation encryption key is invalid.");

            return AesGcmEnvelope.Decrypt(key, secret.Nonce, secret.Ciphertext, secret.Tag, associatedData);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] AssociatedData(Guid organizationId, Guid invitationId, Guid messageId)
    {
        if (organizationId == Guid.Empty || invitationId == Guid.Empty || messageId == Guid.Empty)
            throw new ArgumentException("Invitation encryption identifiers must not be empty.");

        var data = new byte[48];
        organizationId.TryWriteBytes(data.AsSpan(0, 16));
        invitationId.TryWriteBytes(data.AsSpan(16, 16));
        messageId.TryWriteBytes(data.AsSpan(32, 16));
        return data;
    }
}
