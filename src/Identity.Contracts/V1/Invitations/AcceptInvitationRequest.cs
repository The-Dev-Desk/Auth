namespace Identity.Contracts.V1.Invitations;

/// <summary>Requests acceptance of an invitation.</summary>
/// <param name="Token">The invitation token supplied by the recipient.</param>
public sealed record AcceptInvitationRequest(string Token);
