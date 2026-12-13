namespace Identity.Application.Features.Organizations.Create;

/// <summary>Contains the result of an organization creation request.</summary>
/// <param name="Status">The creation outcome.</param>
/// <param name="Organization">The created or replayed organization, when available.</param>
public sealed record OrganizationCreationResult(OrganizationCreationStatus Status, CreatedOrganization? Organization = null);
