namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Stores an application-owned organization-to-Auth0 connection binding.</summary>
internal sealed class OrganizationSsoConnection
{
    public Guid OrganizationId { get; set; }
    public string ConnectionName { get; set; } = null!;
    public string? ConnectionId { get; set; }
    public string Status { get; set; } = null!;
    public long Version { get; set; }
    public Guid? IssuanceOperationId { get; set; }
}
