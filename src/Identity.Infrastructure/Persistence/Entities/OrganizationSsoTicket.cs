namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an encrypted setup ticket for eventual provider revocation.</summary>
internal sealed class OrganizationSsoTicket
{
    /// <summary>Gets or sets the ticket record identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the owning organization identifier.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Gets or sets the identifier of the administrator who requested the ticket.</summary>
    public Guid ActorUserId { get; set; }

    /// <summary>Gets or sets the provider self-service profile identifier.</summary>
    public string ProfileId { get; set; } = null!;

    /// <summary>Gets or sets the encryption key version.</summary>
    public string KeyVersion { get; set; } = null!;

    /// <summary>Gets or sets the encryption nonce.</summary>
    public byte[] Nonce { get; set; } = null!;

    /// <summary>Gets or sets the encrypted ticket.</summary>
    public byte[] Ciphertext { get; set; } = null!;

    /// <summary>Gets or sets the authentication tag.</summary>
    public byte[] Tag { get; set; } = null!;

    /// <summary>Gets or sets when the ticket record was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets when the ticket became eligible for revocation.</summary>
    public DateTimeOffset? RevocationRequiredAt { get; set; }

    /// <summary>Gets or sets when the provider acknowledged revocation.</summary>
    public DateTimeOffset? RevocationRequestedAt { get; set; }

    /// <summary>Gets or sets the most recent revocation attempt time.</summary>
    public DateTimeOffset? LastRevocationAttemptAt { get; set; }
}
