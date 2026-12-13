namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted role in the authorization catalog.</summary>
public sealed class Role
{
    /// <summary>Gets or sets the role identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the role code.</summary>
    public string Code { get; set; } = null!;
}
