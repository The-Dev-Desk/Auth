namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Contains locked invitation state needed for acceptance.</summary>
/// <param name="Id">The invitation identifier.</param>
/// <param name="OrganizationId">The organization identifier.</param>
/// <param name="TokenHash">The invitation token hash.</param>
/// <param name="NormalizedEmail">The normalized invited email address.</param>
/// <param name="Status">The invitation status.</param>
/// <param name="RoleCode">The invited role code.</param>
/// <param name="ExpiresAt">The expiration time.</param>
/// <param name="AcceptedByUserId">The accepting user identifier, if accepted.</param>
/// <param name="Version">The invitation version.</param>
/// <param name="OrganizationActive">Whether the organization is active.</param>
public sealed record InvitationAcceptanceState(Guid Id, Guid OrganizationId, byte[] TokenHash, string NormalizedEmail,
    string Status, string RoleCode, DateTimeOffset ExpiresAt, Guid? AcceptedByUserId, long Version, bool OrganizationActive);
