namespace Identity.Application.Features.Invitations.Accept;

/// <summary>Identifies the existing user and whether the locked identity is valid.</summary>
/// <param name="UserId">The existing user identifier, if present.</param>
/// <param name="Valid">Whether the locked identity is valid.</param>
public sealed record InvitationAcceptanceIdentity(Guid? UserId, bool Valid);
