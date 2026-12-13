namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted organization invitation.</summary>
public sealed class Invitation
{
    /// <summary>Gets or sets the invitation identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the invited organization identifier.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Gets or sets the recipient email address.</summary>
    public string Email { get; set; } = null!;

    /// <summary>Gets or sets the normalized recipient email address.</summary>
    public string NormalizedEmail { get; set; } = null!;

    /// <summary>Gets or sets the role offered by the invitation.</summary>
    public string RoleCode { get; set; } = null!;

    /// <summary>Gets or sets the identifier of the user who created the invitation.</summary>
    public Guid CreatedByUserId { get; set; }

    /// <summary>Gets or sets the invitation token hash.</summary>
    public byte[] TokenHash { get; set; } = null!;

    /// <summary>Gets or sets the invitation status.</summary>
    public string Status { get; set; } = null!;

    /// <summary>Gets or sets when the invitation expires.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Gets or sets the accepting user identifier, if accepted.</summary>
    public Guid? AcceptedByUserId { get; set; }

    /// <summary>Gets or sets the optimistic concurrency version.</summary>
    public long Version { get; set; }
}
