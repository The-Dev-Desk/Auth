using Identity.Application.Features.Invitations.Secrets;

namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Contains the protected content required to deliver an invitation.</summary>
/// <param name="recipientEmail">The recipient email address.</param>
/// <param name="secret">The protected invitation secret.</param>
public sealed class InvitationDeliveryContent(string recipientEmail, ProtectedInvitationSecret secret)
{
    /// <summary>Gets the recipient email address.</summary>
    public string RecipientEmail { get; } = recipientEmail;

    /// <summary>Gets the protected invitation secret.</summary>
    public ProtectedInvitationSecret Secret { get; } = secret;
}
