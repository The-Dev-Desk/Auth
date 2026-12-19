namespace Identity.Contracts.V1.Onboarding;

/// <summary>Requests onboarding with an initial organization.</summary>
/// <param name="OrganizationName">The requested organization name.</param>
/// <param name="Description">An optional description of the organization.</param>
public sealed record CreateOrganizationRequest(string OrganizationName, string? Description = null);
