namespace Identity.Application.Features.Memberships.ChangeRole;

/// <summary>Contains the data required to change a membership role.</summary>
/// <param name="Issuer">The actor's identity provider issuer.</param>
/// <param name="Subject">The actor's provider-issued subject.</param>
/// <param name="OrganizationId">The organization containing the membership.</param>
/// <param name="MembershipId">The membership to update.</param>
/// <param name="RoleCode">The requested fixed role code.</param>
/// <param name="ExpectedVersion">The expected membership version.</param>
/// <param name="CorrelationId">The audit correlation identifier.</param>
public sealed record ChangeMembershipRoleInput(string Issuer, string Subject, Guid OrganizationId, Guid MembershipId,
    string RoleCode, long ExpectedVersion, string CorrelationId);
