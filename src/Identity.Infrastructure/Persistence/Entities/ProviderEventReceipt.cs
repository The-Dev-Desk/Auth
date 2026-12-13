namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Records a provider event already processed for an issuer.</summary>
public sealed class ProviderEventReceipt
{
    /// <summary>Gets or sets the provider issuer.</summary>
    public string Issuer { get; set; } = null!;

    /// <summary>Gets or sets the provider event identifier.</summary>
    public string EventId { get; set; } = null!;

    /// <summary>Gets or sets when the event was received.</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}
