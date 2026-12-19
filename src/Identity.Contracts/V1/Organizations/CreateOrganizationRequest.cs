namespace Identity.Contracts.V1.Organizations;

/// <summary>Requests creation of an additional organization.</summary>
/// <param name="OrganizationName">The requested organization name.</param>
/// <param name="Description">An optional description of the organization.</param>
public sealed record CreateOrganizationRequest(string OrganizationName, string? Description = null);
