namespace Identity.Application.Features.Invitations;

/// <summary>Contains invitation details without the invitation secret.</summary>
/// <param name="Id">The invitation identifier.</param>
/// <param name="Email">The invited email address.</param>
/// <param name="Role">The invited role code.</param>
/// <param name="ExpiresAt">The invitation expiration time.</param>
/// <param name="Status">The invitation status.</param>
/// <param name="Version">The invitation's concurrency version.</param>
public sealed record InvitationMetadata(Guid Id, string Email, string Role, DateTimeOffset ExpiresAt, string Status, long Version);
