namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Retains an opaque organization key for immutable audit records.</summary>
internal sealed class AuditOrganization
{
    /// <summary>Gets or sets the original organization identifier.</summary>
    public Guid Id { get; set; }
}
