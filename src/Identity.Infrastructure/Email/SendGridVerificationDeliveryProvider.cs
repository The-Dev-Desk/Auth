using Identity.Application.Features.Users.Verification;

namespace Identity.Infrastructure.Email;

/// <summary>Sends branded verification links through SendGrid without tracking.</summary>
public sealed class SendGridVerificationDeliveryProvider : IVerificationDeliveryProvider, IDisposable
{
    private readonly SendGridTransport transport;

    /// <summary>Creates a provider with the verification template settings.</summary>
    /// <param name="settings">The validated SendGrid settings.</param>
    public SendGridVerificationDeliveryProvider(SendGridSettings settings)
        : this(settings, new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { }

    /// <summary>Creates a provider with a supplied HTTP transport.</summary>
    /// <param name="settings">The validated SendGrid settings.</param>
    /// <param name="handler">The HTTP handler owned by the provider.</param>
    internal SendGridVerificationDeliveryProvider(SendGridSettings settings, HttpMessageHandler handler)
    {
        transport = new SendGridTransport(settings, handler);
    }

    /// <inheritdoc />
    public async Task SendAsync(string email, Uri link, CancellationToken cancellationToken)
    {
        if (!SendGridSettings.IsValidEmail(email))
            throw new ArgumentException("The recipient email is invalid.", nameof(email));
        if (link is null || !link.IsAbsoluteUri || link.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(link.UserInfo) || link.AbsoluteUri.Length > 8192)
            throw new ArgumentException("The verification link must be a valid HTTPS URL.", nameof(link));

        try
        {
            await transport.SendAsync(email, new { verification_url = link.AbsoluteUri }, cancellationToken);
        }
        catch (SendGridDeliveryException exception)
        {
            throw new VerificationDeliveryException(exception.Message);
        }
    }

    /// <inheritdoc />
    public void Dispose() => transport.Dispose();
}
