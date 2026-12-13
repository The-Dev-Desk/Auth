namespace Identity.Contracts.V1.Memberships;

/// <summary>Requests a membership role change.</summary>
/// <param name="RoleCode">The requested fixed role code.</param>
public sealed record ChangeMembershipRoleRequest(string RoleCode);
