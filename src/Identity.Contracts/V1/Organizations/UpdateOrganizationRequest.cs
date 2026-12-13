namespace Identity.Contracts.V1.Organizations;

/// <summary>Requests an organization name update.</summary>
/// <param name="Name">The requested organization name.</param>
public sealed record UpdateOrganizationRequest(string Name);
