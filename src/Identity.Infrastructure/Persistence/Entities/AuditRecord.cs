namespace Identity.Infrastructure.Persistence.Entities;

/// <summary>Represents a persisted audit event.</summary>
public sealed class AuditRecord
{
    /// <summary>Gets or sets the audit event identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the associated organization identifier, if any.</summary>
    public Guid? OrganizationId { get; set; }

    /// <summary>Gets or sets the category of actor that performed the action.</summary>
    public string ActorType { get; set; } = null!;

    /// <summary>Gets or sets the actor identifier.</summary>
    public string ActorId { get; set; } = null!;

    /// <summary>Gets or sets the affected user identifier, if any.</summary>
    public Guid? SubjectUserId { get; set; }

    /// <summary>Gets or sets the audited action.</summary>
    public string Action { get; set; } = null!;

    /// <summary>Gets or sets the category of the target.</summary>
    public string TargetType { get; set; } = null!;

    /// <summary>Gets or sets the target identifier.</summary>
    public string TargetId { get; set; } = null!;

    /// <summary>Gets or sets when the event occurred.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Gets or sets the recorded reason, if any.</summary>
    public string? Reason { get; set; }

    /// <summary>Gets or sets the serialized state before the action, if recorded.</summary>
    public string? BeforeJson { get; set; }

    /// <summary>Gets or sets the serialized state after the action, if recorded.</summary>
    public string? AfterJson { get; set; }

    /// <summary>Gets or sets the correlation identifier for the action.</summary>
    public string CorrelationId { get; set; } = null!;
}
