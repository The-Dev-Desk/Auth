using System.Security.Cryptography;
using System.Text;
using Identity.Application.Features.Organizations.Sso;

namespace Identity.Infrastructure.Security;

/// <summary>Protects setup ticket URLs with a domain-separated AES-GCM envelope.</summary>
/// <param name="keys">The provider of versioned encryption keys.</param>
public sealed class SsoTicketProtector(IInvitationEncryptionKeyProvider keys) : ISsoTicketProtector
{
    private static readonly byte[] Purpose = Encoding.ASCII.GetBytes("Identity.SsoSetupTicket.v1");

    /// <inheritdoc />
    public async Task<ProtectedSsoTicket> ProtectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, Uri ticket,
        CancellationToken cancellationToken)
    {
        var associatedData = AssociatedData(organizationId, actorUserId, ticketId);
        ArgumentNullException.ThrowIfNull(ticket);
        if (!ticket.IsAbsoluteUri || ticket.Scheme != Uri.UriSchemeHttps || ticket.AbsoluteUri.Length > 2048)
            throw new ArgumentException("The setup ticket is invalid.", nameof(ticket));
        var plaintext = Encoding.UTF8.GetBytes(ticket.AbsoluteUri);
        try
        {
            var key = await keys.GetOwnedActiveKeyAsync(cancellationToken);
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(key.Value);
            try
            {
                if (string.IsNullOrWhiteSpace(key.Version) || key.Version.Length > 64 || key.Value.Length != 32)
                    throw new InvalidOperationException("The active encryption key is invalid.");
                var (nonce, ciphertext, tag) = AesGcmEnvelope.Encrypt(key.Value, plaintext, associatedData);
                return new ProtectedSsoTicket(key.Version, nonce, ciphertext, tag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key.Value);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public async Task<Uri> UnprotectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, ProtectedSsoTicket ticket,
        CancellationToken cancellationToken)
    {
        var associatedData = AssociatedData(organizationId, actorUserId, ticketId);
        ArgumentNullException.ThrowIfNull(ticket);
        if (string.IsNullOrWhiteSpace(ticket.KeyVersion) || ticket.KeyVersion.Length > 64 ||
            ticket.Nonce is not { Length: 12 } || ticket.Ciphertext is not { Length: > 0 and <= 2048 } ||
            ticket.Tag is not { Length: 16 })
            throw new ArgumentException("The protected setup ticket is invalid.", nameof(ticket));
        var key = await keys.GetOwnedKeyAsync(ticket.KeyVersion, cancellationToken);
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            if (key.Length != 32)
                throw new InvalidOperationException("The encryption key is invalid.");
            var plaintext = AesGcmEnvelope.Decrypt(key, ticket.Nonce, ticket.Ciphertext, ticket.Tag, associatedData);
            try
            {
                if (!Uri.TryCreate(Encoding.UTF8.GetString(plaintext), UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttps || uri.AbsoluteUri.Length > 2048)
                    throw new CryptographicException("The protected setup ticket is invalid.");
                return uri;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] AssociatedData(Guid organizationId, Guid actorUserId, Guid ticketId)
    {
        if (organizationId == Guid.Empty || actorUserId == Guid.Empty || ticketId == Guid.Empty)
            throw new ArgumentException("Setup ticket identifiers must not be empty.");
        var data = new byte[Purpose.Length + 48];
        Purpose.CopyTo(data, 0);
        organizationId.TryWriteBytes(data.AsSpan(Purpose.Length, 16));
        actorUserId.TryWriteBytes(data.AsSpan(Purpose.Length + 16, 16));
        ticketId.TryWriteBytes(data.AsSpan(Purpose.Length + 32, 16));
        return data;
    }
}
