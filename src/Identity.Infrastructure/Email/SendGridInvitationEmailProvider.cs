using Identity.Application.Features.Invitations.Delivery;
using Identity.Domain.Organizations;

namespace Identity.Infrastructure.Email;

/// <summary>Sends invitation links through SendGrid without click or open tracking.</summary>
public sealed class SendGridInvitationEmailProvider : IInvitationEmailProvider, IDisposable
{
    private readonly SendGridTransport transport;

    /// <summary>Creates a provider using the specified SendGrid settings.</summary>
    /// <param name="settings">The validated sender and API key settings.</param>
    public SendGridInvitationEmailProvider(SendGridSettings settings)
        : this(settings, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { }

    /// <summary>Creates an invitation email provider with a supplied HTTP transport.</summary>
    /// <param name="settings">The validated sender and API key settings.</param>
    /// <param name="handler">The HTTP handler owned by the provider.</param>
    internal SendGridInvitationEmailProvider(SendGridSettings settings, HttpMessageHandler handler)
    {
        transport = new SendGridTransport(settings, handler);
    }

    /// <inheritdoc />
    public async Task SendAsync(string recipientEmail, string organizationName, Uri invitationLink, CancellationToken cancellationToken)
    {
        if (!SendGridSettings.IsValidEmail(recipientEmail))
            throw new ArgumentException("The recipient email is invalid.", nameof(recipientEmail));

        if (!OrganizationNameRules.IsValid(organizationName))
            throw new ArgumentException("The organization name is invalid.", nameof(organizationName));

        if (invitationLink is null || !invitationLink.IsAbsoluteUri || invitationLink.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(invitationLink.UserInfo) || invitationLink.AbsoluteUri.Length > 2048)
            throw new ArgumentException("The invitation link must be a valid HTTPS URL without user information.", nameof(invitationLink));

        try
        {
            await transport.SendAsync(recipientEmail,
                new { invitation_url = invitationLink.AbsoluteUri, organization_name = organizationName }, cancellationToken);
        }
        catch (SendGridDeliveryException exception)
        {
            throw new InvitationEmailException(exception.Message, exception.Retryable);
        }
    }

    /// <inheritdoc />
    public void Dispose() => transport.Dispose();
}
