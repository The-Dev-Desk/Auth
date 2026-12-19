using Identity.Application.Features.Audit;
using Identity.Contracts.V1.Audit;

namespace Identity.Api.Features.Audit;

/// <summary>Maps application audit records to API response contracts.</summary>
internal static class AuditResponseMapping
{
    /// <summary>Converts an audit-record projection to its API response.</summary>
    /// <param name="value">The audit-record projection.</param>
    /// <returns>The corresponding response contract.</returns>
    internal static AuditRecordResponse ToResponse(this AuditRecordDetails value) =>
        new(value.Id, value.ActorType, value.ActorId, value.Action, value.TargetType, value.TargetId,
            value.OccurredAt, value.Reason, value.CorrelationId, value.ActorEmail, value.AffectedEmail);
}
