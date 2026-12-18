namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Protects setup ticket URLs for later revocation.</summary>
public interface ISsoTicketProtector
{
    /// <summary>Encrypts a ticket and binds it to its owning organization, actor, and record.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="actorUserId">The acting user identifier.</param>
    /// <param name="ticketId">The ticket identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="ticket">The sensitive ticket URL to encrypt.</param>
    /// <returns>The encrypted ticket and its authentication data.</returns>
    Task<ProtectedSsoTicket> ProtectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, Uri ticket,
        CancellationToken cancellationToken);

    /// <summary>Authenticates and decrypts a ticket for revocation.</summary>
    /// <param name="organizationId">The organization identifier.</param>
    /// <param name="actorUserId">The acting user identifier.</param>
    /// <param name="ticketId">The ticket identifier.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <param name="ticket">The encrypted ticket and authentication data.</param>
    /// <returns>The decrypted ticket URI.</returns>
    Task<Uri> UnprotectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, ProtectedSsoTicket ticket,
        CancellationToken cancellationToken);
}

/// <summary>Contains an encrypted setup ticket.</summary>
/// <param name="KeyVersion">The key version.</param>
/// <param name="Nonce">The nonce.</param>
/// <param name="Ciphertext">The ciphertext.</param>
/// <param name="Tag">The tag.</param>
public sealed record ProtectedSsoTicket(string KeyVersion, byte[] Nonce, byte[] Ciphertext, byte[] Tag);
