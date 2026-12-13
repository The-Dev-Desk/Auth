namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Indicates that invitation email delivery failed.</summary>
/// <param name="message">A sanitized description of the failure.</param>
/// <param name="retryable">Whether the failure can be retried.</param>
public sealed class InvitationEmailException(string message, bool retryable) : Exception(message)
{
    /// <summary>Gets whether the delivery failure can be retried.</summary>
    public bool Retryable { get; } = retryable;
}
