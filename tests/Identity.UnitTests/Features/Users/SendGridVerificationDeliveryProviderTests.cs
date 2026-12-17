using System.Net;
using System.Text.Json;
using Identity.Application.Features.Users.Verification;
using Identity.Infrastructure.Email;
using Xunit;

namespace Identity.UnitTests.Features.Users;

/// <summary>Verifies branded verification delivery requests and failures.</summary>
public sealed class SendGridVerificationDeliveryProviderTests
{
    /// <summary>Checks the verification link is passed to the template without tracking.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SendsVerificationTemplateWithoutTracking()
    {
        var link = new Uri("https://app.example.invalid/email-verification#secret");
        var handler = new Handler(async request =>
        {
            Assert.True(request.Options.TryGetValue(new HttpRequestOptionsKey<bool>("Identity.SensitiveRequest"), out var sensitive) && sensitive);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var personalization = body.RootElement.GetProperty("personalizations")[0];
            Assert.Equal("person@example.invalid", personalization.GetProperty("to")[0].GetProperty("email").GetString());
            Assert.Equal(link.AbsoluteUri, personalization.GetProperty("dynamic_template_data").GetProperty("verification_url").GetString());
            Assert.False(body.RootElement.GetProperty("tracking_settings").GetProperty("click_tracking").GetProperty("enable").GetBoolean());
            Assert.False(body.RootElement.GetProperty("tracking_settings").GetProperty("open_tracking").GetProperty("enable").GetBoolean());
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        });
        using var provider = new SendGridVerificationDeliveryProvider(Settings(), handler);
        await provider.SendAsync("person@example.invalid", link, CancellationToken.None);
    }

    /// <summary>Checks provider errors are sanitized and unsafe URLs are rejected.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsUnsafeLinksAndSanitizesProviderFailure()
    {
        var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("private provider response")
        }));
        using var provider = new SendGridVerificationDeliveryProvider(Settings(), handler);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            provider.SendAsync("person@example.invalid", new Uri("http://app.example.invalid"), CancellationToken.None));
        var error = await Assert.ThrowsAsync<VerificationDeliveryException>(() =>
            provider.SendAsync("person@example.invalid", new Uri("https://app.example.invalid/#secret"), CancellationToken.None));
        Assert.DoesNotContain("private", error.Message);
        Assert.DoesNotContain("secret", error.Message);
    }

    private static SendGridSettings Settings() => new("test-key", "sender@example.invalid", "d-1234567890abcdef");

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
