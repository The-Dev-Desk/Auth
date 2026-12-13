using System.Text.Json;
using Identity.Infrastructure.Persistence.Entities;

namespace Identity.Infrastructure.Persistence.Auditing;

/// <summary>Creates consistently attributed audit records and serializes their state snapshots.</summary>
internal static class AuditRecords
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Creates an audit record attributed to an application user.</summary>
    /// <param name="organizationId">The affected tenant, or null for a global action.</param>
    /// <param name="actorUserId">The acting user's identifier.</param>
    /// <param name="action">The action code.</param>
    /// <param name="targetType">The affected resource type.</param>
    /// <param name="targetId">The affected resource identifier.</param>
    /// <param name="occurredAt">The action timestamp.</param>
    /// <param name="correlationId">The request correlation identifier.</param>
    /// <param name="reason">The optional reason for the action.</param>
    /// <param name="beforeJson">The optional previous state as JSON.</param>
    /// <param name="afterJson">The optional resulting state as JSON.</param>
    /// <returns>A new audit record with a generated identifier.</returns>
    public static AuditRecord ForUser(Guid? organizationId, Guid actorUserId, string action, string targetType,
        Guid targetId, DateTimeOffset occurredAt, string correlationId, string? reason = null,
        string? beforeJson = null, string? afterJson = null) => new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ActorType = "user",
            ActorId = actorUserId.ToString(),
            Action = action,
            TargetType = targetType,
            TargetId = targetId.ToString(),
            OccurredAt = occurredAt,
            CorrelationId = correlationId,
            Reason = reason,
            BeforeJson = beforeJson,
            AfterJson = afterJson
        };

    /// <summary>Creates a tenant audit record attributed to a system actor.</summary>
    /// <param name="organizationId">The affected tenant identifier.</param>
    /// <param name="actorId">The system actor identifier.</param>
    /// <param name="action">The action code.</param>
    /// <param name="targetType">The affected resource type.</param>
    /// <param name="targetId">The affected resource identifier.</param>
    /// <param name="occurredAt">The action timestamp.</param>
    /// <param name="correlationId">The operation correlation identifier.</param>
    /// <returns>A new audit record with a generated identifier.</returns>
    public static AuditRecord ForSystem(Guid organizationId, string actorId, string action, string targetType,
        Guid targetId, DateTimeOffset occurredAt, string correlationId) => new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ActorType = "system",
            ActorId = actorId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId.ToString(),
            OccurredAt = occurredAt,
            CorrelationId = correlationId
        };

    /// <summary>Serializes an audit state snapshot using web JSON conventions.</summary>
    /// <typeparam name="T">The snapshot value type.</typeparam>
    /// <param name="value">The state snapshot to serialize.</param>
    /// <returns>The snapshot JSON.</returns>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);
}
