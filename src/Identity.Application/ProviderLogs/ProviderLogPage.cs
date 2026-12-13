namespace Identity.Application.ProviderLogs;

/// <summary>Represents a page of provider security events.</summary>
/// <param name="NextUrl">The provider URL for the next page.</param>
/// <param name="Events">The events returned in this page.</param>
public sealed record ProviderLogPage(string NextUrl, IReadOnlyList<ProviderLogEvent> Events);
