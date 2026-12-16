using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Identity.Infrastructure.Email;

internal sealed class SendGridTransport : IDisposable
{
    private static readonly HttpRequestOptionsKey<bool> SensitiveRequestKey = new("Identity.SensitiveRequest");
    private readonly SendGridSettings settings;
    private readonly HttpClient client;

    public SendGridTransport(SendGridSettings settings, HttpMessageHandler handler)
    {
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        client = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(10) };
    }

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

    public void Dispose() => client.Dispose();
}

internal sealed class SendGridDeliveryException(string message, bool retryable) : Exception(message)
{
    public bool Retryable { get; } = retryable;
}
