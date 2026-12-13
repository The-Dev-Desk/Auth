namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an encrypted invitation token and its delivery state.</summary>
public sealed class OutboxSecret
{
    /// <summary>Gets or sets the delivery message identifier.</summary>
    public Guid MessageId { get; set; }

    /// <summary>Gets or sets the organization identifier.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Gets or sets the invitation identifier.</summary>
    public Guid InvitationId { get; set; }

    /// <summary>Gets or sets the version of the encryption key.</summary>
    public string KeyVersion { get; set; } = null!;

    /// <summary>Gets or sets the encryption nonce.</summary>
    public byte[] Nonce { get; set; } = null!;

    /// <summary>Gets or sets the encrypted invitation token.</summary>
    public byte[] Ciphertext { get; set; } = null!;

    /// <summary>Gets or sets the authentication tag.</summary>
    public byte[] Tag { get; set; } = null!;

    /// <summary>Gets or sets when the secret expires.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Gets or sets the delivery status.</summary>
    public string DeliveryStatus { get; set; } = "pending";

    /// <summary>Gets or sets the number of delivery attempts.</summary>
    public int DeliveryAttempts { get; set; }

    /// <summary>Gets or sets when the next delivery attempt may begin.</summary>
    public DateTimeOffset DeliveryAvailableAt { get; set; }

    /// <summary>Gets or sets the current delivery lease owner, if any.</summary>
    public string? DeliveryLeaseOwner { get; set; }

    /// <summary>Gets or sets when the current delivery lease expires, if leased.</summary>
    public DateTimeOffset? DeliveryLeaseUntil { get; set; }

    /// <summary>Gets or sets the last recorded delivery error, if any.</summary>
    public string? DeliveryLastError { get; set; }
}
