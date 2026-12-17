namespace Identity.Application.Features.Organizations.Sso;

/// <summary>Protects setup ticket URLs for later revocation.</summary>
public interface ISsoTicketProtector
{
    /// <summary>Encrypts a ticket and binds it to its owning organization, actor, and record.</summary>
    Task<ProtectedSsoTicket> ProtectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, Uri ticket,
        CancellationToken cancellationToken);

    /// <summary>Authenticates and decrypts a ticket for revocation.</summary>
    Task<Uri> UnprotectAsync(Guid organizationId, Guid actorUserId, Guid ticketId, ProtectedSsoTicket ticket,
        CancellationToken cancellationToken);
}

/// <summary>Contains an encrypted setup ticket.</summary>
public sealed record ProtectedSsoTicket(string KeyVersion, byte[] Nonce, byte[] Ciphertext, byte[] Tag);
