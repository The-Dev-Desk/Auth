namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted permission in the authorization catalog.</summary>
public sealed class Permission
{
    /// <summary>Gets or sets the permission identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the permission code.</summary>
    public string Code { get; set; } = null!;
}
