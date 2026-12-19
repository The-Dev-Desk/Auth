namespace Identity.Contracts.V1.Organizations;

/// <summary>Contains the number of active memberships in an organization.</summary>
/// <param name="MemberCount">The number of active memberships.</param>
public sealed record OrganizationMemberCountResponse(int MemberCount);
