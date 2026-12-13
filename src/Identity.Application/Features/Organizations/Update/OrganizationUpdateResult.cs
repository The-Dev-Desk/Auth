namespace Identity.Application.Features.Organizations.Update;

/// <summary>Contains the result of an organization update.</summary>
/// <param name="Status">The update outcome.</param>
/// <param name="Version">The resulting organization version, when available.</param>
public sealed record OrganizationUpdateResult(OrganizationUpdateStatus Status, long? Version = null);
