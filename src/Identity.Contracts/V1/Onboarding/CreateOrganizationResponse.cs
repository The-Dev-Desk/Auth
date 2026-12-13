namespace Identity.Contracts.V1.Onboarding;

/// <summary>Identifies the user, organization, and membership created during onboarding.</summary>
/// <param name="UserId">The onboarded user identifier.</param>
/// <param name="OrganizationId">The initial organization identifier.</param>
/// <param name="MembershipId">The owner's membership identifier.</param>
public sealed record CreateOrganizationResponse(Guid UserId, Guid OrganizationId, Guid MembershipId);
