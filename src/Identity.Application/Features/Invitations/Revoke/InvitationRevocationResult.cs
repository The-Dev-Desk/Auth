namespace Identity.Application.Features.Invitations.Revoke;

/// <summary>Contains the result of an invitation revocation request.</summary>
/// <param name="Status">The revocation outcome.</param>
/// <param name="Version">The resulting invitation version, when available.</param>
public sealed record InvitationRevocationResult(InvitationRevocationStatus Status, long? Version = null);
