namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Links a provider-issued identity to a local user.</summary>
public sealed class ExternalIdentity
{
    /// <summary>Gets or sets the identity record identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the local user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the identity provider issuer.</summary>
    public string Issuer { get; set; } = null!;

    /// <summary>Gets or sets the subject identifier issued by the provider.</summary>
    public string Subject { get; set; } = null!;
}
