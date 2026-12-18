using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Identity.Application.Identity;
using Identity.Infrastructure.Persistence.Idempotency;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Identity.IntegrationTests.Features.Onboarding;

/// <summary>Exercises verification requests across independent API hosts.</summary>
/// <param name="fixture">The test fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class VerificationResendHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Checks authentication, shared quota, concurrency, and untrusted request bodies.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ResendIsAuthenticatedAndAtomicAcrossReplicas()
    {
        using var key = RSA.Create(2048);
        var provider = new RecordingProvider();
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var firstFactory = Configure(baseFactory, provider, true);
        using var secondFactory = Configure(baseFactory, provider, true);
        using var first = CreateClient(firstFactory);
        using var second = CreateClient(secondFactory);
        using var anonymous = await first.PostAsync("/v1/me/verification-email", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var untrustedKey = RSA.Create(2048);
        using var invalid = await Send(first, Token(untrustedKey, "untrusted"));
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        var subject = Guid.NewGuid().ToString("N");
        var token = Token(key, subject);
        var requests = Enumerable.Range(0, 10).Select(i => Send(i % 2 == 0 ? first : second, token));
        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Accepted));
            Assert.Equal(8, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
            Assert.Equal(2, provider.Calls);
            Assert.Equal((Issuer, subject), provider.Identity);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }

        using var anotherUser = await Send(second, Token(key, Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.Accepted, anotherUser.StatusCode);
    }

    /// <summary>Checks that the default is disabled and failures consume quota without disclosure.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DisabledAndProviderFailureDoNotClaimDelivery()
    {
        using var key = RSA.Create(2048);
        var provider = new RecordingProvider { Fail = true };
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var disabledFactory = Configure(baseFactory, provider, false);
        using var enabledFactory = Configure(baseFactory, provider, true);
        using var disabled = CreateClient(disabledFactory);
        using var enabled = CreateClient(enabledFactory);
        var token = Token(key, Guid.NewGuid().ToString("N"));
        using var unavailable = await Send(disabled, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(0, provider.Calls);
        using var failed = await Send(enabled, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain("private", await failed.Content.ReadAsStringAsync());
        using var retry = await Send(enabled, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, retry.StatusCode);
        using var limited = await Send(enabled, token);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(2, provider.Calls);
    }

    /// <summary>Checks that the existing restricted API database role can enforce the quota.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedLimiterWorksWithApiRuntimePermissions()
    {
        await using var first = CreateContext();
        await using var second = CreateContext();
        await first.Database.OpenConnectionAsync();
        await second.Database.OpenConnectionAsync();
        await first.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
        try
        {
            await second.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'identity_api_test'");
            try
            {
                var subject = Guid.NewGuid().ToString("N");
                var attempts = await Task.WhenAll(
                    new VerificationResendLimiter(first).TryAcquireAsync(Issuer, subject, CancellationToken.None),
                    new VerificationResendLimiter(second).TryAcquireAsync(Issuer, subject, CancellationToken.None));
                Assert.All(attempts, attempt => Assert.True(attempt.Allowed));
                var limited = await new VerificationResendLimiter(first).TryAcquireAsync(Issuer, subject, CancellationToken.None);
                Assert.False(limited.Allowed);
                Assert.InRange(limited.RetryAfterSeconds, 1, 600);
            }
            finally { await second.Database.ExecuteSqlRawAsync("REVERT"); }
        }
        finally { await first.Database.ExecuteSqlRawAsync("REVERT"); }
    }

    /// <summary>Checks that unavailable shared storage blocks provider calls.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task DatabaseFailureFailsClosed()
    {
        using var key = RSA.Create(2048);
        var provider = new RecordingProvider();
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var configured = Configure(baseFactory, provider, true);
        using var broken = configured.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IVerificationResendLimiter>();
            services.AddScoped<IVerificationResendLimiter, BrokenLimiter>();
        }));
        using var client = CreateClient(broken);
        using var response = await Send(client, Token(key, Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.DoesNotContain("private", await response.Content.ReadAsStringAsync());
    }

    /// <summary>Checks that distinct accounts cannot exceed the shared provider budget.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ProviderBudgetIsSharedAcrossDistinctAccountsAndHosts()
    {
        await using var cleanup = CreateContext();
        await cleanup.IdempotencyRecords.Where(x => x.Operation == "verification-email-global").ExecuteDeleteAsync();
        var secondsIntoWindow = await cleanup.Database.SqlQueryRaw<int>(
            "SELECT CAST(DATEDIFF_BIG(second, '20000101', SYSUTCDATETIME()) % 600 AS int) AS [Value]").SingleAsync();
        if (secondsIntoWindow >= 580)
            await Task.Delay(TimeSpan.FromSeconds(601 - secondsIntoWindow));
        try
        {
            var results = new List<bool>();
            for (var batch = 0; batch < 11; batch++)
            {
                var attempts = Enumerable.Range(0, 10).Select(async _ =>
                {
                    await using var context = CreateContext();
                    return (await new VerificationResendLimiter(context).TryAcquireAsync(
                        Issuer, Guid.NewGuid().ToString("N"), CancellationToken.None)).Allowed;
                });
                results.AddRange(await Task.WhenAll(attempts));
            }
            Assert.Equal(100, results.Count(x => x));
            Assert.Equal(10, results.Count(x => !x));

            using var key = RSA.Create(2048);
            var provider = new RecordingProvider();
            using var factory = CreateFactory(key, new FakeIdentityProvider());
            using var enabled = Configure(factory, provider, true);
            using var client = CreateClient(enabled);
            using var response = await Send(client, Token(key, Guid.NewGuid().ToString("N")));
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            Assert.Equal(0, provider.Calls);
        }
        finally
        {
            await cleanup.IdempotencyRecords.Where(x => x.Operation == "verification-email-global").ExecuteDeleteAsync();
        }
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Identity.Api.Program> Configure(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Identity.Api.Program> factory, RecordingProvider provider, bool enabled) =>
        factory.WithWebHostBuilder(builder =>
        {
            if (enabled)
                builder.UseSetting("Iam:VerificationEmailResendEnabled", "true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IVerificationEmailProvider>();
                if (enabled)
                    services.AddSingleton<IVerificationEmailProvider>(provider);
                else
                {
                    services.AddSingleton<IVerificationEmailProvider>(_ => throw new InvalidOperationException("Provider resolved while disabled"));
                    services.RemoveAll<IVerificationResendLimiter>();
                    services.AddScoped<IVerificationResendLimiter>(_ => throw new InvalidOperationException("Limiter resolved while disabled"));
                }
            });
        });

    private static async Task<HttpResponseMessage> Send(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/me/verification-email")
        {
            Content = JsonContent.Create(new { user_id = "attacker-chosen", email = "other@example.invalid" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private sealed class RecordingProvider : IVerificationEmailProvider
    {
        private int calls;
        public int Calls => calls;
        public bool Fail { get; set; }
        public (string, string) Identity { get; private set; }

        /// <inheritdoc />
        public Task RequestVerificationAsync(string issuer, string subject, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            Identity = (issuer, subject);
            if (Fail) throw new IdentityProviderUnavailableException("private provider details");
            return Task.CompletedTask;
        }

    }

    private sealed class BrokenLimiter : IVerificationResendLimiter
    {
        /// <inheritdoc />
        public Task<VerificationResendReservation> TryAcquireAsync(string issuer, string subject, CancellationToken cancellationToken) =>
            throw new TestDatabaseException();
    }

    private sealed class TestDatabaseException() : DbException("private database detail");
}
