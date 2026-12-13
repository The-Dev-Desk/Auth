namespace Identity.Contracts.V1.Invitations;

/// <summary>Contains the result of accepting an invitation.</summary>
/// <param name="OrganizationId">The organization identifier.</param>
/// <param name="UserId">The accepting user identifier.</param>
/// <param name="Replayed">Whether a previous acceptance was replayed.</param>
public sealed record AcceptInvitationResponse(Guid OrganizationId, Guid UserId, bool Replayed);
