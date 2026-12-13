namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an idempotent operation's request fingerprint and result.</summary>
public sealed class IdempotencyRecord
{
    /// <summary>Gets or sets the record identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the hash identifying the requesting principal.</summary>
    public byte[] PrincipalHash { get; set; } = null!;

    /// <summary>Gets or sets the operation name.</summary>
    public string Operation { get; set; } = null!;

    /// <summary>Gets or sets the caller's idempotency key.</summary>
    public string Key { get; set; } = null!;

    /// <summary>Gets or sets the request fingerprint.</summary>
    public byte[] RequestHash { get; set; } = null!;

    /// <summary>Gets or sets the serialized operation result.</summary>
    public string ResponseJson { get; set; } = null!;

    /// <summary>Gets or sets when the record expires.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}
