namespace Identity.Application.Features.Audit;

/// <summary>Contains an audit record visible to an authorized tenant reader.</summary>
/// <param name="Id">The audit record identifier.</param>
/// <param name="ActorType">The type of actor that performed the action.</param>
/// <param name="ActorId">The actor identifier.</param>
/// <param name="Action">The recorded action.</param>
/// <param name="TargetType">The type of target affected by the action.</param>
/// <param name="TargetId">The target identifier.</param>
/// <param name="OccurredAt">The time when the action occurred.</param>
/// <param name="Reason">The recorded reason, if one was supplied.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
/// <param name="ActorEmail">The actor's current email when available and authorized.</param>
/// <param name="AffectedEmail">The affected person's current email when available and authorized.</param>
public sealed record AuditRecordDetails(Guid Id, string ActorType, string ActorId, string Action,
    string TargetType, string TargetId, DateTimeOffset OccurredAt, string? Reason, string CorrelationId,
    string? ActorEmail = null, string? AffectedEmail = null);
