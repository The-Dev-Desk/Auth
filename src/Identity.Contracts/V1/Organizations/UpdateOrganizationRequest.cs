namespace Identity.Contracts.V1.Organizations;

/// <summary>Requests an organization name update.</summary>
/// <param name="Name">The requested organization name.</param>
/// <param name="Description">The new description, an empty string to clear it, or null to leave it unchanged.</param>
public sealed record UpdateOrganizationRequest(string Name, string? Description = null);
