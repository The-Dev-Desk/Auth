namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains organization details.</summary>
/// <param name="Id">The organization identifier.</param>
/// <param name="Name">The organization name.</param>
/// <param name="Version">The organization's concurrency version.</param>
/// <param name="Description">The optional organization description.</param>
public sealed record OrganizationResponse(Guid Id, string Name, long Version, string? Description = null);
