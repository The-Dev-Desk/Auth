namespace Identity.Application.Features.Organizations;

/// <summary>Contains organization details.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The organization name.</param>
/// <param name="Version">The organization's concurrency version.</param>
public sealed record OrganizationDetails(Guid Id, string Name, long Version);
