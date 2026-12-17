using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Identity.Infrastructure.Email;

/// <summary>Sends templated messages using the SendGrid API.</summary>
internal sealed class SendGridTransport : IDisposable
{
    private static readonly HttpRequestOptionsKey<bool> SensitiveRequestKey = new("Identity.SensitiveRequest");
    private readonly SendGridSettings settings;
    private readonly HttpClient client;

    /// <summary>Creates a transport with the supplied settings and HTTP handler.</summary>
    /// <param name="settings">The SendGrid settings.</param>
    /// <param name="handler">The HTTP handler owned by the transport.</param>
    public SendGridTransport(SendGridSettings settings, HttpMessageHandler handler)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        client = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>Submits a templated message to SendGrid.</summary>
    /// <param name="recipientEmail">The recipient email address.</param>
    /// <param name="templateData">The dynamic template data.</param>
    /// <param name="cancellationToken">A token for cancelling the operation.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task SendAsync(string recipientEmail, object templateData, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.sendgrid.com/v3/mail/send")
        {
            Content = JsonContent.Create(new
            {
                personalizations = new[] { new { to = new[] { new { email = recipientEmail } }, dynamic_template_data = templateData } },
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
                throw new SendGridDeliveryException($"The email provider returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500);
        }
        catch (HttpRequestException)
        {
            throw new SendGridDeliveryException("The email provider could not be reached.", true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SendGridDeliveryException("The email provider request timed out.", true);
        }
    }

    /// <inheritdoc />
    public void Dispose() => client.Dispose();
}

/// <summary>Indicates that a SendGrid delivery attempt failed.</summary>
/// <param name="message">The sanitized failure description.</param>
/// <param name="retryable">Whether the delivery may be retried.</param>
internal sealed class SendGridDeliveryException(string message, bool retryable) : Exception(message)
{
    /// <summary>Gets whether the delivery may be retried.</summary>
    public bool Retryable { get; } = retryable;
}
