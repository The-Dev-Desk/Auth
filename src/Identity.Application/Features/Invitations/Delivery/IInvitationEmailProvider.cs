namespace Identity.Application.Features.Invitations.Delivery;

/// <summary>Sends invitation email through a delivery provider.</summary>
public interface IInvitationEmailProvider
{
    /// <summary>Sends an invitation link to a recipient.</summary>
    /// <param name="recipientEmail">The recipient email address.</param>
    /// <param name="organizationName">The name of the inviting organization.</param>
    /// <param name="invitationLink">The invitation acceptance link.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the send operation.</returns>
    Task SendAsync(string recipientEmail, string organizationName, Uri invitationLink, CancellationToken cancellationToken);
}
