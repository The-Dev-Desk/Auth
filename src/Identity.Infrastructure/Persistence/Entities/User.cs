namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted local user.</summary>
public sealed class User
{
    /// <summary>Gets or sets the user identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the user status.</summary>
    public string Status { get; set; } = null!;

    /// <summary>Gets or sets the user's display name.</summary>
    public string DisplayName { get; set; } = null!;

    /// <summary>Gets or sets the user's email address.</summary>
    public string Email { get; set; } = null!;

    /// <summary>Gets or sets the normalized email address.</summary>
    public string NormalizedEmail { get; set; } = null!;

    /// <summary>Gets the invariant revision.</summary>
    public long InvariantRevision { get; private set; }
}
