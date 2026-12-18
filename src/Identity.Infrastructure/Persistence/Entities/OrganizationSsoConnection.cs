namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an application-owned organization-to-Auth0 connection binding.</summary>
internal sealed class OrganizationSsoConnection
{
    /// <summary>Gets or sets the owning organization identifier.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Gets or sets the reserved provider connection name.</summary>
    public string ConnectionName { get; set; } = null!;

    /// <summary>Gets or sets the provider connection identifier, when known.</summary>
    public string? ConnectionId { get; set; }

    /// <summary>Gets or sets the connection lifecycle status.</summary>
    public string Status { get; set; } = null!;

    /// <summary>Gets or sets the concurrency version.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets the active ticket issuance fence.</summary>
    public Guid? IssuanceOperationId { get; set; }
}
