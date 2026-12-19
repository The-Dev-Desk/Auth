namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted organization.</summary>
public sealed class Organization
{
    /// <summary>Gets or sets the organization identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the organization name.</summary>
    public string Name { get; set; } = null!;

    /// <summary>Gets or sets the optional description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets the organization status.</summary>
    public string Status { get; set; } = null!;

    /// <summary>Gets or sets when the organization was most recently archived, if recorded.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Gets or sets the owning user identifier.</summary>
    public Guid OwnerUserId { get; set; }

    /// <summary>Gets or sets the optimistic concurrency version.</summary>
    public long Version { get; set; }

    /// <summary>Gets the invariant revision.</summary>
    public long InvariantRevision { get; private set; }
}
