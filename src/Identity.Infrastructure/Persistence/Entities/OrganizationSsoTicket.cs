namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an encrypted setup ticket for eventual provider revocation.</summary>
internal sealed class OrganizationSsoTicket
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid ActorUserId { get; set; }
    public string ProfileId { get; set; } = null!;
    public string KeyVersion { get; set; } = null!;
    public byte[] Nonce { get; set; } = null!;
    public byte[] Ciphertext { get; set; } = null!;
    public byte[] Tag { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevocationRequiredAt { get; set; }
    public DateTimeOffset? RevocationRequestedAt { get; set; }
    public DateTimeOffset? LastRevocationAttemptAt { get; set; }
}
