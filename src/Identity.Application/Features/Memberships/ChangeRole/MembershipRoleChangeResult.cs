namespace Identity.Application.Features.Memberships.ChangeRole;

/// <summary>Contains the result of a membership role change.</summary>
/// <param name="Status">The operation outcome.</param>
/// <param name="Version">The resulting membership version, when available.</param>
public sealed record MembershipRoleChangeResult(MembershipRoleChangeStatus Status, long? Version = null);
