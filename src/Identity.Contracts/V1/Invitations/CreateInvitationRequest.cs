namespace Identity.Contracts.V1.Invitations;

/// <summary>Requests an invitation for an organization.</summary>
/// <param name="Email">The invited email address.</param>
/// <param name="RoleId">The identifier of the invited role.</param>
/// <param name="ExpiresAt">The requested invitation expiration time.</param>
public sealed record CreateInvitationRequest(string Email, Guid RoleId, DateTimeOffset ExpiresAt);
