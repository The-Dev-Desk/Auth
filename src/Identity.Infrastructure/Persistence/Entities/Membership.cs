namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a user's membership in an organization.</summary>
public sealed class Membership
{
    /// <summary>Gets or sets the membership identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the organization identifier.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Gets or sets the user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the membership role code.</summary>
    public string RoleCode { get; set; } = null!;

    /// <summary>Gets or sets whether the membership is active.</summary>
    public bool IsActive { get; set; }

    /// <summary>Gets or sets the organization-specific display name, if any.</summary>
    public string? TenantDisplayName { get; set; }

    /// <summary>Gets or sets the optimistic concurrency version.</summary>
    public long Version { get; set; }
}
