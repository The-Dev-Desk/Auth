using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Domain.Organizations;

namespace Identity.Infrastructure.Email;

/// <summary>Sends invitation links through SendGrid without click or open tracking.</summary>
public sealed class SendGridInvitationEmailProvider : IInvitationEmailProvider, IDisposable
{
    private static readonly HttpRequestOptionsKey<bool> SensitiveRequestKey = new("Identity.SensitiveRequest");
    private readonly SendGridSettings settings;
    private readonly HttpClient client;

    /// <summary>Creates a provider using the specified SendGrid settings.</summary>
    /// <param name="settings">The validated sender and API key settings.</param>
    public SendGridInvitationEmailProvider(SendGridSettings settings)
        : this(settings, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { }

    /// <summary>Creates an invitation email provider with a supplied HTTP transport.</summary>
    /// <param name="settings">The validated sender and API key settings.</param>
    /// <param name="handler">The HTTP handler owned by the provider.</param>
    internal SendGridInvitationEmailProvider(SendGridSettings settings, HttpMessageHandler handler)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        client = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(10) };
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

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.sendgrid.com/v3/mail/send")
        {
            Content = JsonContent.Create(new
            {
                personalizations = new[]
                {
                    new
                    {
                        to = new[] { new { email = recipientEmail } },
                        dynamic_template_data = new { invitation_url = invitationLink.AbsoluteUri, organization_name = organizationName }
                    }
                },
                from = new { email = settings.SenderEmail },
                template_id = settings.TemplateId,
                tracking_settings = new { click_tracking = new { enable = false, enable_text = false }, open_tracking = new { enable = false } }
            })
        };
        request.Options.Set(SensitiveRequestKey, true);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Accepted)
                throw new InvitationEmailException($"The email provider returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500);
        }
        catch (HttpRequestException)
        {
            throw new InvitationEmailException("The email provider could not be reached.", true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvitationEmailException("The email provider request timed out.", true);
        }
    }

    /// <inheritdoc />
    public void Dispose() => client.Dispose();
}
