using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Application.Features.Users.Verification;
using Identity.Application.Identity;
using Identity.Contracts.V1.Users;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Exercises the application-managed verification HTTP flow.</summary>
/// <param name="fixture">The test fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class VerificationHandoffHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Checks authentication, confidential handoff, provider verification, and replay.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task HandoffRequiresAuthenticationToSendAndProviderVerificationToContinue()
    {
        using var key = RSA.Create(2048);
        var identity = new FakeIdentityProvider { Verified = false, Email = "person@example.invalid" };
        var delivery = new Delivery();
        using var baseFactory = CreateFactory(key, identity);
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Iam:ManagedVerificationEnabled", "true");
            builder.UseSetting("Iam:KeyVaultUri", "https://example.vault.azure.net/");
            builder.UseSetting("Iam:KeyVaultInvitationKeySecretName", "invitation-key");
            builder.UseSetting("Iam:VerificationSpaOrigin", "https://app.example.invalid/");
            builder.UseSetting("Iam:VerificationSendGridApiKey", "test-key");
            builder.UseSetting("Iam:VerificationSenderEmail", "sender@example.invalid");
            builder.UseSetting("Iam:VerificationTemplateId", "d-1234567890abcdef");
            builder.UseSetting("Iam:VerificationAuth0ClientId", "ticket-client");
            builder.UseSetting("Iam:VerificationAuth0ClientSecret", "ticket-secret");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IInvitationEncryptionKeyProvider>();
                services.AddSingleton<IInvitationEncryptionKeyProvider, Keys>();
                services.RemoveAll<IVerificationTicketProvider>();
                services.AddSingleton<IVerificationTicketProvider, Tickets>();
                services.RemoveAll<IVerificationDeliveryProvider>();
                services.AddSingleton<IVerificationDeliveryProvider>(delivery);
            });
        });
        using var client = CreateClient(factory);
        using var anonymous = await client.PostAsJsonAsync("/v1/me/verification-handoff", new VerificationEmailRequest(null));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var subject = Guid.NewGuid().ToString("N");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/me/verification-handoff")
        {
            Content = JsonContent.Create(new VerificationEmailRequest(null))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, subject));
        using var sent = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        Assert.Equal("no-store", sent.Headers.CacheControl!.ToString());
        Assert.Equal("person@example.invalid", delivery.Email);
        using var resend = new HttpRequestMessage(HttpMethod.Post, "/v1/me/verification-handoff")
        {
            Content = JsonContent.Create(new VerificationEmailRequest(null))
        };
        resend.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, subject));
        using var resent = await client.SendAsync(resend);
        Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
        using var third = new HttpRequestMessage(HttpMethod.Post, "/v1/me/verification-handoff")
        {
            Content = JsonContent.Create(new VerificationEmailRequest(null))
        };
        third.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, subject));
        using var limited = await client.SendAsync(third);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var retrySeconds = limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        await using var db = CreateContext();
        var currentSeconds = await db.Database.SqlQueryRaw<int>(
            "SELECT CAST(600 - DATEDIFF_BIG(second, '20000101', SYSUTCDATETIME()) % 600 AS int) AS [Value]").SingleAsync();
        if (currentSeconds > retrySeconds)
            Assert.InRange(retrySeconds, 1, 3);
        else
            Assert.InRange(retrySeconds - currentSeconds, 0, 3);
        Assert.Equal(2, delivery.Calls);
        var credential = delivery.Link!.Fragment[1..];
        using var pending = await client.PostAsJsonAsync("/v1/verification-handoffs/resolve", new ResolveVerificationHandoffRequest(credential));
        var pendingBody = await pending.Content.ReadFromJsonAsync<VerificationHandoffResponse>();
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        Assert.Equal("no-store", pending.Headers.CacheControl!.ToString());
        Assert.False(pendingBody!.Verified);
        Assert.Null(pendingBody.Email);
        Assert.Null(pendingBody.Subject);

        identity.Verified = true;
        using var complete = await client.PostAsJsonAsync("/v1/verification-handoffs/resolve", new ResolveVerificationHandoffRequest(credential));
        var completedBody = await complete.Content.ReadFromJsonAsync<VerificationHandoffResponse>();
        Assert.True(completedBody!.Verified);
        Assert.Equal(subject, completedBody.Subject);
        Assert.Equal("person@example.invalid", completedBody.Email);
        Assert.Null(completedBody.Ticket);
        using var replay = await client.PostAsJsonAsync("/v1/verification-handoffs/resolve", new ResolveVerificationHandoffRequest(credential));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var invalid = await client.PostAsJsonAsync("/v1/verification-handoffs/resolve", new ResolveVerificationHandoffRequest("invalid"));
        Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
        Assert.Equal("no-store", invalid.Headers.CacheControl!.ToString());
    }

    /// <summary>Checks that unavailable quota storage prevents managed delivery without disclosing details.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task HandoffFailsClosedWhenSharedLimiterIsUnavailable()
    {
        using var key = RSA.Create(2048);
        var delivery = new Delivery();
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Iam:ManagedVerificationEnabled", "true");
            builder.UseSetting("Iam:KeyVaultUri", "https://example.vault.azure.net/");
            builder.UseSetting("Iam:KeyVaultInvitationKeySecretName", "invitation-key");
            builder.UseSetting("Iam:VerificationSpaOrigin", "https://app.example.invalid/");
            builder.UseSetting("Iam:VerificationSendGridApiKey", "test-key");
            builder.UseSetting("Iam:VerificationSenderEmail", "sender@example.invalid");
            builder.UseSetting("Iam:VerificationTemplateId", "d-1234567890abcdef");
            builder.UseSetting("Iam:VerificationAuth0ClientId", "ticket-client");
            builder.UseSetting("Iam:VerificationAuth0ClientSecret", "ticket-secret");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IVerificationResendLimiter>();
                services.AddScoped<IVerificationResendLimiter, BrokenLimiter>();
                services.RemoveAll<IVerificationDeliveryProvider>();
                services.AddSingleton<IVerificationDeliveryProvider>(delivery);
            });
        });
        using var client = CreateClient(factory);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/me/verification-handoff")
        {
            Content = JsonContent.Create(new VerificationEmailRequest(null))
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, Guid.NewGuid().ToString("N")));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, delivery.Calls);
        Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
    }

    private sealed class BrokenLimiter : IVerificationResendLimiter
    {
        /// <inheritdoc />
        public Task<VerificationResendReservation> TryAcquireAsync(string issuer, string subject, CancellationToken cancellationToken) =>
            throw new TestDatabaseException();
    }

    private sealed class TestDatabaseException() : DbException("private database detail");

    private sealed class Delivery : IVerificationDeliveryProvider
    {
        public Uri? Link { get; private set; }
        public string? Email { get; private set; }
        public int Calls { get; private set; }
        /// <inheritdoc />
        public Task SendAsync(string email, Uri link, CancellationToken cancellationToken)
        {
            Calls++;
            Email = email;
            Link = link;
            return Task.CompletedTask;
        }
    }

    private sealed class Tickets : IVerificationTicketProvider
    {
        /// <inheritdoc />
        public Task<Uri> CreateVerificationTicketAsync(string issuer, string subject, Uri resultUrl, int lifetimeSeconds,
            CancellationToken cancellationToken) => Task.FromResult(new Uri("https://identity.example.invalid/verify?ticket=secret"));
    }

    private sealed class Keys : IInvitationEncryptionKeyProvider
    {
        private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
        /// <inheritdoc />
        public Task<InvitationEncryptionKey> GetOwnedActiveKeyAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new InvitationEncryptionKey("0123456789abcdef0123456789abcdef", (byte[])key.Clone()));
        /// <inheritdoc />
        public Task<byte[]> GetOwnedKeyAsync(string version, CancellationToken cancellationToken) =>
            Task.FromResult((byte[])key.Clone());
    }
}
