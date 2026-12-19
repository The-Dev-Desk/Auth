using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Identity.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Identity.IntegrationTests.Http;

/// <summary>Exercises the shared request budgets across independent API hosts.</summary>
/// <param name="fixture">The shared SQL Server fixture.</param>
[Collection(DatabaseCollection.Name)]
public sealed class SharedRateLimitHttpTests(DatabaseFixture fixture) : HttpTestBase(fixture)
{
    /// <summary>Enforces read limits across replicas without spending the onboarding budget.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ReadBudgetIsSharedAndIndependentOfSensitiveOperations()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), authenticatedLimit: 1, readAuthenticatedLimit: 2);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), authenticatedLimit: 1, readAuthenticatedLimit: 2);
        using var one = Configure(baseOne, hashKey, "100");
        using var two = Configure(baseTwo, hashKey, "100");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();
        var token = Token(key, Guid.NewGuid().ToString("N"));

        Assert.Equal(200, (await SendAsync(one, "198.51.100.1", token)).Status);
        Assert.Equal(200, (await SendAsync(two, "198.51.100.1", token)).Status);
        Assert.Equal(429, (await SendAsync(one, "198.51.100.1", token)).Status);
        var firstSensitive = await SendAsync(two, "198.51.100.1", token, "POST", "/v1/onboarding/organizations");
        Assert.NotEqual(429, firstSensitive.Status);
        Assert.Equal(429, (await SendAsync(one, "198.51.100.1", token, "POST", "/v1/onboarding/organizations")).Status);
    }

    /// <summary>Enforces source and global budgets across two hosts and keeps policies independent.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedBudgetsApplyAcrossReplicasAndPoliciesRemainIndependent()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), readAnonymousLimit: 2);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), readAnonymousLimit: 2);
        using var one = Configure(baseOne, hashKey, "3");
        using var two = Configure(baseTwo, hashKey, "3");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();

        Assert.Equal(401, (await SendAsync(one, "198.51.100.1")).Status);
        Assert.Equal(401, (await SendAsync(one, "198.51.100.1")).Status);
        var sourceLimited = await SendAsync(two, "::ffff:198.51.100.1");
        Assert.Equal(429, sourceLimited.Status);
        Assert.InRange(int.Parse(sourceLimited.RetryAfter!), 1, 60);
        Assert.Equal(401, (await SendAsync(two, "198.51.100.2")).Status);
        Assert.Equal(429, (await SendAsync(one, "198.51.100.3")).Status);
        Assert.Equal(401, (await SendAsync(two, "198.51.100.3", method: "DELETE",
            path: $"/v1/memberships/{Guid.NewGuid():D}")).Status);
    }

    /// <summary>Applies shared quotas before the enterprise client guard across replicas.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedBudgetAndEnterpriseClientGuardBothApply()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), readAuthenticatedLimit: 2,
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), readAuthenticatedLimit: 2,
            invitationKeys: new FakeInvitationKeys(), enterpriseSsoEnabled: true);
        using var one = Configure(baseOne, hashKey, "100");
        using var two = Configure(baseTwo, hashKey, "100");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();
        var token = Token(key, Guid.NewGuid().ToString("N"), clientId: "untrusted-client");

        Assert.Equal(403, (await SendAsync(one, "198.51.100.1", token)).Status);
        Assert.Equal(403, (await SendAsync(two, "198.51.100.1", token)).Status);
        Assert.Equal(429, (await SendAsync(one, "198.51.100.1", token)).Status);
    }

    /// <summary>Enforces a subject budget even when a caller changes source and replica.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task AuthenticatedSubjectCannotBypassQuotaByChangingSource()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), readAuthenticatedLimit: 2);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), readAuthenticatedLimit: 2);
        using var one = Configure(baseOne, hashKey, "100");
        using var two = Configure(baseTwo, hashKey, "100");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();
        var token = Token(key, Guid.NewGuid().ToString("N"));

        Assert.Equal(200, (await SendAsync(one, "198.51.100.1", token)).Status);
        Assert.Equal(200, (await SendAsync(two, "198.51.100.2", token)).Status);
        Assert.Equal(429, (await SendAsync(one, "198.51.100.3", token)).Status);
        Assert.Equal(200, (await SendAsync(two, "198.51.100.3", Token(key, Guid.NewGuid().ToString("N")))).Status);
    }

    /// <summary>Never admits more concurrent requests than the shared global budget.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task ConcurrentRequestsAcrossReplicasCannotOvershootGlobalBudget()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider());
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider());
        using var one = Configure(baseOne, hashKey, "4");
        using var two = Configure(baseTwo, hashKey, "4");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();

        var results = await Task.WhenAll(Enumerable.Range(1, 12).Select(i =>
            SendAsync(i % 2 == 0 ? one : two, $"198.51.100.{i}")));
        Assert.Equal(4, results.Count(result => result.Status == 401));
        Assert.Equal(8, results.Count(result => result.Status == 429));
    }

    /// <summary>Protects API routes that do not carry an existing named rate-limit policy.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedBudgetAlsoProtectsUnannotatedApiRoutes()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), anonymousLimit: 1);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), anonymousLimit: 1);
        using var one = Configure(baseOne, hashKey, "100");
        using var two = Configure(baseTwo, hashKey, "100");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();

        Assert.Equal(404, (await SendAsync(one, "198.51.100.1", path: "/v1/not-a-route")).Status);
        Assert.Equal(429, (await SendAsync(two, "198.51.100.1", path: "/v1/not-a-route")).Status);
    }

    /// <summary>Uses forwarded addresses only when the immediate proxy is trusted.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedSourceBudgetDoesNotTrustForgedForwardedAddresses()
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider(), readAnonymousLimit: 1);
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider(), readAnonymousLimit: 1);
        using var one = Configure(baseOne, hashKey, "100", trustedProxy: true);
        using var two = Configure(baseTwo, hashKey, "100", trustedProxy: true);
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();

        Assert.Equal(401, (await SendAsync(one, "10.2.1.1", forwardedFor: "198.51.100.1")).Status);
        Assert.Equal(401, (await SendAsync(two, "10.2.1.1", forwardedFor: "198.51.100.2")).Status);
        Assert.Equal(429, (await SendAsync(two, "10.2.1.1", forwardedFor: "198.51.100.1")).Status);
        Assert.Equal(401, (await SendAsync(one, "203.0.113.1", forwardedFor: "198.51.100.3")).Status);
        Assert.Equal(429, (await SendAsync(two, "203.0.113.1", forwardedFor: "198.51.100.4")).Status);
    }

    /// <summary>Fails closed when replicas disagree about the shared key or budget.</summary>
    /// <param name="differentKey">Whether the replicas have different keys rather than limits.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InconsistentReplicaConfigurationFailsClosed(bool differentKey)
    {
        using var key = RSA.Create(2048);
        var hashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var baseOne = CreateFactory(key, new FakeIdentityProvider());
        using var baseTwo = CreateFactory(key, new FakeIdentityProvider());
        using var one = Configure(baseOne, hashKey, "100");
        using var two = Configure(baseTwo,
            differentKey ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) : hashKey,
            differentKey ? "100" : "101");
        _ = one.Server;
        _ = two.Server;
        await PrepareWindowAsync();

        Assert.Equal(401, (await SendAsync(one, "198.51.100.1")).Status);
        var response = await SendAsync(two, "198.51.100.2");
        Assert.Equal(503, response.Status);
        Assert.Equal("1", response.RetryAfter);
    }

    /// <summary>Fails closed when the shared store cannot be reached.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task UnavailableSharedStoreReturnsServiceUnavailable()
    {
        using var key = RSA.Create(2048);
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider(),
            connectionString: "Server=127.0.0.1,1;Database=identity;User ID=dummy;Password=dummy;Encrypt=True;TrustServerCertificate=True;Connect Timeout=1");
        using var factory = Configure(baseFactory, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "10");
        var response = await SendAsync(factory, "198.51.100.1");
        Assert.Equal(503, response.Status);
        Assert.Equal("1", response.RetryAfter);
    }

    /// <summary>Documents shared protection responses on routes without a named policy.</summary>
    /// <returns>A task representing the asynchronous operation.</returns>
    [Fact]
    public async Task SharedProtectionResponsesAreDocumented()
    {
        using var key = RSA.Create(2048);
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = Configure(baseFactory, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), "10");
        using var client = CreateClient(factory);
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var responses = document.RootElement.GetProperty("paths").GetProperty("/v1/me")
            .GetProperty("get").GetProperty("responses");
        foreach (var status in new[] { "429", "503" })
        {
            var response = responses.GetProperty(status);
            Assert.True(response.GetProperty("headers").TryGetProperty("Retry-After", out _));
            Assert.True(response.GetProperty("content").TryGetProperty("application/problem+json", out _));
        }
    }

    /// <summary>Rejects missing, invalid, and incorrectly sized shared hashing keys.</summary>
    /// <param name="hashKey">The configured base64 key.</param>
    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("AQID")]
    public void InvalidSharedHashKeyFailsStartup(string hashKey)
    {
        using var key = RSA.Create(2048);
        using var baseFactory = CreateFactory(key, new FakeIdentityProvider());
        using var factory = Configure(baseFactory, hashKey, "10");
        Assert.Throws<InvalidOperationException>(() => factory.Server);
    }

    private static WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> factory, string key, string globalLimit,
        bool trustedProxy = false) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Iam:SharedRateLimitingEnabled", "true");
            builder.UseSetting("Iam:SharedRateLimitHashKey", key);
            builder.UseSetting("Iam:SharedGlobalPermitLimit", globalLimit);
            if (trustedProxy) builder.UseSetting("Iam:TrustedProxyNetworks:0", "10.2.0.0/16");
        });

    private static async Task<(int Status, string? RetryAfter)> SendAsync(WebApplicationFactory<Program> factory,
        string source, string? token = null, string method = "GET", string path = "/v1/capabilities",
        string? forwardedFor = null)
    {
        var context = await factory.Server.SendAsync(request =>
        {
            request.Connection.RemoteIpAddress = IPAddress.Parse(source);
            request.Request.Method = method;
            request.Request.Path = path;
            request.Request.Scheme = "https";
            request.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            if (token is not null) request.Request.Headers.Authorization = $"Bearer {token}";
            if (forwardedFor is not null)
            {
                request.Request.Headers["X-Forwarded-For"] = forwardedFor;
                request.Request.Headers["X-Forwarded-Proto"] = "https";
            }
        });
        return (context.Response.StatusCode, context.Response.Headers.RetryAfter.ToString());
    }

    private async Task PrepareWindowAsync()
    {
        await using var db = CreateContext();
        var second = await db.Database.SqlQueryRaw<int>("SELECT DATEPART(second, SYSUTCDATETIME()) AS [Value]").SingleAsync();
        if (second >= 45) await Task.Delay(TimeSpan.FromSeconds(61 - second));
        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.SharedRateLimitBuckets");
    }
}
