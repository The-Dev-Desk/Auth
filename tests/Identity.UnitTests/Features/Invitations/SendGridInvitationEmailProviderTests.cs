using System.Net;
using System.Text.Json;
using Identity.Application.Features.Invitations.Delivery;
using Identity.Infrastructure.Email;
using Xunit;

namespace Identity.UnitTests.Features.Invitations;

/// <summary>Verifies SendGrid invitation email requests and failures.</summary>
public sealed class SendGridInvitationEmailProviderTests
{
    private const string TemplateId = "d-f43daeeaef504760851f727007e0b5d0";

    /// <summary>Checks dynamic template delivery disables tracking and marks the request sensitive.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SendsDynamicTemplateWithTrackingDisabledAndMarksRequestSensitive()
    {
        var link = new Uri("https://app.example.invalid/invitations/accept#test-token");
        var handler = new Handler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.sendgrid.com/v3/mail/send", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("test-api-key", request.Headers.Authorization.Parameter);
            Assert.True(request.Options.TryGetValue(new HttpRequestOptionsKey<bool>("Identity.SensitiveRequest"), out var sensitive) && sensitive);

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("sender@example.invalid", body.RootElement.GetProperty("from").GetProperty("email").GetString());

            var personalization = body.RootElement.GetProperty("personalizations")[0];
            Assert.Equal("person@example.invalid", personalization.GetProperty("to")[0].GetProperty("email").GetString());
            Assert.Equal(TemplateId, body.RootElement.GetProperty("template_id").GetString());
            Assert.Equal(link.AbsoluteUri, personalization.GetProperty("dynamic_template_data").GetProperty("invitation_url").GetString());
            Assert.Equal("R&D <Partners>", personalization.GetProperty("dynamic_template_data").GetProperty("organization_name").GetString());
            Assert.False(body.RootElement.TryGetProperty("subject", out _));
            Assert.False(body.RootElement.TryGetProperty("content", out _));

            var tracking = body.RootElement.GetProperty("tracking_settings");
            Assert.False(tracking.GetProperty("click_tracking").GetProperty("enable").GetBoolean());
            Assert.False(tracking.GetProperty("click_tracking").GetProperty("enable_text").GetBoolean());
            Assert.False(tracking.GetProperty("open_tracking").GetProperty("enable").GetBoolean());

            return new HttpResponseMessage(HttpStatusCode.Accepted);
        });
        using var provider = new SendGridInvitationEmailProvider(new SendGridSettings("test-api-key", "sender@example.invalid", TemplateId), handler);
        await provider.SendAsync("person@example.invalid", "R&D <Partners>", link, CancellationToken.None);
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>Checks provider errors are classified for retry and sanitized.</summary>
    /// <param name="status">The provider HTTP status.</param>
    /// <param name="retryable">Whether the error should be retried.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.Redirect, false)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    public async Task ProviderFailuresAreSanitizedAndClassified(HttpStatusCode status, bool retryable)
    {
        var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("secret provider response") }));
        using var provider = new SendGridInvitationEmailProvider(new SendGridSettings("test-api-key", "sender@example.invalid", TemplateId), handler);
        var error = await Assert.ThrowsAsync<InvitationEmailException>(() => provider.SendAsync("person@example.invalid", "Example", new Uri("https://app.example.invalid/#test-token"), CancellationToken.None));
        Assert.Equal(retryable, error.Retryable);
        Assert.DoesNotContain("secret provider response", error.Message);
        Assert.DoesNotContain("test-token", error.Message);
        Assert.DoesNotContain("test-api-key", error.Message);
        Assert.DoesNotContain("person@example.invalid", error.Message);
    }

    /// <summary>Checks unsafe inputs are rejected and network errors do not leak details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsUnsafeInputAndReportsNetworkErrorsWithoutLeakingDetails()
    {
        Assert.Throws<ArgumentException>(() => new SendGridSettings("bad key", "sender@example.invalid", TemplateId));
        Assert.Throws<ArgumentException>(() => new SendGridSettings("test-key", "not-an-email", TemplateId));
        Assert.DoesNotContain("test-key", new SendGridSettings("test-key", "sender@example.invalid", TemplateId).ToString());
        var handler = new Handler(_ => throw new HttpRequestException("secret network details"));
        using var provider = new SendGridInvitationEmailProvider(new SendGridSettings("test-key", "sender@example.invalid", TemplateId), handler);
        await Assert.ThrowsAsync<ArgumentException>(() => provider.SendAsync("invalid", "Example", new Uri("https://app.example.invalid"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.SendAsync("person@example.invalid", "Example\nInjected", new Uri("https://app.example.invalid"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.SendAsync("person@example.invalid", "Example", new Uri("http://app.example.invalid"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.SendAsync("person@example.invalid", "Example", new Uri("https://user:pass@app.example.invalid"), CancellationToken.None));
        Assert.Equal(0, handler.Calls);
        var error = await Assert.ThrowsAsync<InvitationEmailException>(() => provider.SendAsync("person@example.invalid", "Example", new Uri("https://app.example.invalid"), CancellationToken.None));
        Assert.True(error.Retryable);
        Assert.DoesNotContain("secret network details", error.Message);
    }

    /// <summary>Checks malformed dynamic template IDs are rejected at startup.</summary>
    /// <param name="templateId">The invalid template ID.</param>
    [Theory]
    [InlineData("")]
    [InlineData("d-")]
    [InlineData("not-a-template")]
    [InlineData("d-invalid")]
    [InlineData("d-123 ")]
    public void RejectsInvalidTemplateIds(string templateId) =>
        Assert.Throws<ArgumentException>(() => new SendGridSettings("test-key", "sender@example.invalid", templateId));

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        /// <summary>Gets the number of HTTP requests handled.</summary>
        public int Calls { get; private set; }
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request);
        }
    }
}
