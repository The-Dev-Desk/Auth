namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Tracks the next page and version of a provider-log stream.</summary>
public sealed class ProviderCheckpoint
{
    /// <summary>Gets or sets the provider issuer.</summary>
    public string Issuer { get; set; } = null!;

    /// <summary>Gets or sets the URL of the next page to read.</summary>
    public string NextUrl { get; set; } = null!;

    /// <summary>Gets or sets when the checkpoint was last updated.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Gets or sets the checkpoint version used to fence stale pages.</summary>
    public long Version { get; set; }
}
