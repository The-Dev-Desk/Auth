namespace Identity.Contracts.V1.Invitations;

/// <summary>Contains authentication guidance for an invitation.</summary>
/// <param name="Email">The invited email, omitted for previously accepted invitations.</param>
/// <param name="AccountStatus">The account status: existing, new, unknown, or accepted.</param>
/// <param name="SsoConnection">The invitation organization's enterprise connection, if active.</param>
public sealed record PrepareInvitationResponse(string? Email, string AccountStatus, string? SsoConnection = null);
