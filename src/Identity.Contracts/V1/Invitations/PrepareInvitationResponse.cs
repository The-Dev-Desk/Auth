namespace Identity.Contracts.V1.Invitations;

/// <summary>Contains authentication guidance for an invitation.</summary>
/// <param name="Email">The invited email, omitted for previously accepted invitations.</param>
/// <param name="AccountStatus">The account status: existing, new, unknown, or accepted.</param>
public sealed record PrepareInvitationResponse(string? Email, string AccountStatus);
