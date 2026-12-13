namespace Identity.Application.Features.Invitations.Secrets;

/// <summary>Indicates that an invitation encryption key could not be obtained.</summary>
/// <param name="message">A sanitized description of the failure.</param>
public sealed class InvitationEncryptionKeyUnavailableException(string message) : Exception(message);
