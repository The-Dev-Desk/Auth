namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Contains locked invitation state needed for revocation.</summary>
/// <param name="Id">The invitation identifier.</param>
/// <param name="OrganizationId">The organization issuing the invitation.</param>
/// <param name="Status">The current invitation status.</param>
/// <param name="ExpiresAt">The invitation expiration time.</param>
/// <param name="Version">The current concurrency version.</param>
public sealed record InvitationRevocationState(Guid Id, Guid OrganizationId, string Status, DateTimeOffset ExpiresAt, long Version);
