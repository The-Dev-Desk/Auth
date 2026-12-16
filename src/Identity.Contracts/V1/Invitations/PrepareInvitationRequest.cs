namespace Identity.Contracts.V1.Invitations;

/// <summary>Contains an invitation credential for authentication preparation.</summary>
public sealed record PrepareInvitationRequest
{
    /// <summary>Gets the invitation token.</summary>
    public required string Token { get; init; }
}
