namespace Identity.Contracts.V1.Invitations;

/// <summary>Contains the result of revoking an invitation.</summary>
/// <param name="Version">The invitation's concurrency version.</param>
/// <param name="AlreadyRevoked">Whether the invitation had already been revoked.</param>
public sealed record RevokeInvitationResponse(long Version, bool AlreadyRevoked);
