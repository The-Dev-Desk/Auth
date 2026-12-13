namespace Identity.Application.ProviderLogs;

/// <summary>Represents the persisted position of provider log ingestion.</summary>
/// <param name="NextUrl">The URL from which ingestion resumes.</param>
/// <param name="Version">The checkpoint's concurrency version.</param>
/// <param name="UpdatedAt">The checkpoint's last update time.</param>
public sealed record ProviderLogCheckpoint(string NextUrl, long Version, DateTimeOffset UpdatedAt);
