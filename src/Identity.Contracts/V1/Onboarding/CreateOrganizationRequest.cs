namespace Identity.Contracts.V1.Onboarding;

/// <summary>Requests onboarding with an initial organization.</summary>
/// <param name="OrganizationName">The requested organization name.</param>
public sealed record CreateOrganizationRequest(string OrganizationName);
