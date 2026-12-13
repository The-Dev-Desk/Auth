namespace Identity.Application.ProviderLogs;

/// <summary>Represents a security event returned by the identity provider.</summary>
/// <param name="Id">The provider's event identifier.</param>
/// <param name="Kind">The provider-neutral event category.</param>
/// <param name="Subject">The associated provider subject, when present.</param>
/// <param name="OccurredAt">The event's occurrence time.</param>
public sealed record ProviderLogEvent(string Id, ProviderLogEventKind Kind, string? Subject, DateTimeOffset OccurredAt);
